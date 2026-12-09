using System.Text.Json;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Events;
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
        var handler = new PomSubmissionEventHandler(logger);
        var body = Envelope();

        await handler.HandleAsync(EventEnvelopeReader.Read(body).Envelope!, body, cancellationToken);

        Assert.Equal(PomSubmissionEventTypes.All, handler.EventTypes);
        var entry = Assert.Single(logger.Entries);
        Snapshot.Match(Json(new { level = entry.Level.ToString(), message = entry.Message }));
    }

    [Fact]
    public async Task HandleAsync_WhenOptionalFieldsAreMissing_StillLogsTheEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var logger = new CapturingLogger<PomSubmissionEventHandler>();
        var handler = new PomSubmissionEventHandler(logger);

        var body = """{"eventId":"event-2","eventType":"PomSubmissionSaved"}""";

        await handler.HandleAsync(EventEnvelopeReader.Read(body).Envelope!, body, cancellationToken);

        var entry = Assert.Single(logger.Entries);
        Snapshot.Match(Json(new { level = entry.Level.ToString(), message = entry.Message }));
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
