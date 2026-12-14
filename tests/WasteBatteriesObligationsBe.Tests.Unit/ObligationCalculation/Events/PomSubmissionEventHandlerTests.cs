using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.HeaderPropagation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using System.Text.Json;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.Tests.Common;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Events;

public class PomSubmissionEventHandlerTests
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n"
    };

    [Fact]
    public async Task HandleAsync_WhenTheEnvelopeIsRead_LogsTheEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var logger = new CapturingLogger<PomSubmissionEventHandler>();
        var calculations = Substitute.For<IObligationCalculationService>();
        var (handler, headers) = Handler(logger, calculations);
        calculations
            .CalculateForSchemeAndSubmissionYearAsync(Arg.Any<SchemeSubmissionYear>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(headers.Headers);
                Assert.Equal("corr-1", headers.Headers["x-cdp-request-id"].ToString());
                return Task.FromResult<IReadOnlyList<ObligationCalculationModel>>([]);
            });
        var body = Envelope();

        await handler.HandleAsync(EventEnvelopeReader.Read(body).Envelope!, body, cancellationToken);

        Assert.Equal(PomSubmissionEventTypes.All, handler.EventTypes);
        await calculations.Received(1).CalculateForSchemeAndSubmissionYearAsync(
            Arg.Is<SchemeSubmissionYear>(request =>
                request.SchemeOrgId == "scheme-1"
                && request.CompliancePeriodYear == 2026
                && request.Trigger!.Type == ObligationTrigger.Event
                && request.Trigger.EventId == "event-1"
                && request.Trigger.CorrelationId == "corr-1"
                && request.Trigger.Actor == null
                && request.Trigger.Reason == null),
            cancellationToken);
        var entry = Assert.Single(logger.Entries);
        Snapshot.Match(Json(new { level = entry.Level.ToString(), message = entry.Message }));
    }

    [Fact]
    public async Task HandleAsync_WhenOptionalFieldsAreMissing_StillLogsTheEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var logger = new CapturingLogger<PomSubmissionEventHandler>();
        var calculations = Substitute.For<IObligationCalculationService>();
        var (handler, headers) = Handler(logger, calculations);
        calculations
            .CalculateForSchemeAndSubmissionYearAsync(Arg.Any<SchemeSubmissionYear>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<ObligationCalculationModel>>>(_ =>
            {
                Assert.NotNull(headers.Headers);
                Assert.False(headers.Headers.ContainsKey("x-cdp-request-id"));
                throw new ValidationException([new ValidationFailure("schemeOrgId", "schemeOrgId is required.")]);
            });
        var body = """{"eventId":"event-2","eventType":"PomSubmissionSaved"}""";

        var exception = await Assert.ThrowsAsync<ValidationException>(() =>
            handler.HandleAsync(EventEnvelopeReader.Read(body).Envelope!, body, cancellationToken));

        Assert.Contains("schemeOrgId", exception.Message, StringComparison.Ordinal);
        await calculations.Received(1).CalculateForSchemeAndSubmissionYearAsync(
            Arg.Is<SchemeSubmissionYear>(request =>
                request.SchemeOrgId == null
                && request.CompliancePeriodYear == null
                && request.Trigger!.Type == ObligationTrigger.Event
                && request.Trigger.EventId == "event-2"
                && request.Trigger.CorrelationId == null),
            cancellationToken);
        var read = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Information);
        Snapshot.Match(Json(new { level = read.Level.ToString(), message = read.Message }));
        var failed = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Same(exception, failed.Exception);
        Assert.Equal(
            "Failed event event-2 of type PomSubmissionSaved for subject  scheme  compliance year (null) correlation ",
            failed.Message);
    }

    [Fact]
    public async Task HandleAsync_WhenTheBodyIsNotAPomSubmission_Throws()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var logger = new CapturingLogger<PomSubmissionEventHandler>();
        var calculations = Substitute.For<IObligationCalculationService>();
        var (handler, _) = Handler(logger, calculations);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(
                new EventEnvelope { EventId = "event-3", EventType = PomSubmissionEventTypes.Created },
                "not-json",
                cancellationToken));

        Assert.Contains("not an envelope", exception.Message, StringComparison.Ordinal);
        var failed = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.Same(exception, failed.Exception);
        Assert.Equal(
            "Failed event event-3 of type PomSubmissionCreated for subject  scheme  compliance year (null) correlation ",
            failed.Message);
        await calculations.DidNotReceive()
            .CalculateForSchemeAndSubmissionYearAsync(Arg.Any<SchemeSubmissionYear>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_WhenTheCallerCancels_RethrowsWithoutLoggingAFailure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var logger = new CapturingLogger<PomSubmissionEventHandler>();
        var calculations = Substitute.For<IObligationCalculationService>();
        var (handler, _) = Handler(logger, calculations);
        var cancelled = new OperationCanceledException(cancellation.Token);
        calculations
            .CalculateForSchemeAndSubmissionYearAsync(Arg.Any<SchemeSubmissionYear>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<ObligationCalculationModel>>>(_ => throw cancelled);
        var body = Envelope();

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            handler.HandleAsync(EventEnvelopeReader.Read(body).Envelope!, body, cancellation.Token));

        Assert.Same(cancelled, exception);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    private static (PomSubmissionEventHandler Handler, HeaderPropagationValues Headers) Handler(
        CapturingLogger<PomSubmissionEventHandler> logger,
        IObligationCalculationService calculations)
    {
        var services = new ServiceCollection();
        services.AddSingleton(calculations);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TraceHeader"] = "x-cdp-request-id" })
            .Build();
        var headers = new HeaderPropagationValues();
        services.AddSingleton(headers);
        var scopes = services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        return (new PomSubmissionEventHandler(scopes, configuration, logger), headers);
    }

    private static string Envelope() =>
        """
        {
          "eventId": "event-1",
          "eventType": "PomSubmissionCreated",
          "subjectId": "scheme-1:2026",
          "schemeOrgId": "scheme-1",
          "compliancePeriodYear": 2026,
          "correlationId": "corr-1"
        }
        """;

    private static string Json(object value) =>
        JsonSerializer.Serialize(value, s_json) + "\n";
}
