using Microsoft.AspNetCore.HeaderPropagation;
using Microsoft.Extensions.Primitives;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.Utils.Logging;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Events;

// Obligation calculation's handler for the submit service's POM events.
// It calculates from the scheme's current submissions and stores the next version for each
// compliance year that submission year affects. The trigger on each version is this event.
// A second delivery is calculated again. The same submissions produce the same figure.
// Stopping that duplicate version comes later. The handler is a singleton, so each event
// opens a scope for the scoped calculation service. The submissions client propagates the
// trace header, which the HTTP middleware normally fills in. There is no request here.
// A failure is logged with the same event details and rethrown. The consumer leaves the message.
internal sealed class PomSubmissionEventHandler(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<PomSubmissionEventHandler> logger) : IEventHandler
{
    public IReadOnlyCollection<string> EventTypes => PomSubmissionEventTypes.All;

    public async Task HandleAsync(EventEnvelope envelope, string body, CancellationToken cancellationToken)
    {
        PomSubmissionEvent? submission = null;
        try
        {
            var read = EventEnvelopeReader.Read<PomSubmissionEvent>(body);
            if (read.Envelope is not PomSubmissionEvent parsed)
            {
                throw new InvalidOperationException(read.Error ?? "Event message was rejected.");
            }

            submission = parsed;
            logger.ReadPomSubmissionEvent(
                envelope.EventId,
                envelope.EventType,
                submission.SubjectId ?? envelope.SubjectId ?? "",
                submission.SchemeOrgId ?? "",
                submission.CompliancePeriodYear,
                submission.CorrelationId ?? envelope.CorrelationId ?? "");

            using var scope = scopes.CreateScope();
            var headers = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
            var traceHeader = configuration.GetValue<string>("TraceHeader");
            var correlationId = submission.CorrelationId ?? envelope.CorrelationId;
            if (!string.IsNullOrWhiteSpace(traceHeader) && !string.IsNullOrWhiteSpace(correlationId))
            {
                headers[traceHeader] = correlationId;
            }

            scope.ServiceProvider.GetRequiredService<HeaderPropagationValues>().Headers = headers;
            var calculations = scope.ServiceProvider.GetRequiredService<IObligationCalculationService>();
            await calculations.CalculateForSchemeAndSubmissionYearAsync(
                new SchemeSubmissionYear
                {
                    SchemeOrgId = submission.SchemeOrgId,
                    CompliancePeriodYear = submission.CompliancePeriodYear,
                    Trigger = new ObligationTrigger
                    {
                        Type = ObligationTrigger.Event,
                        EventId = submission.EventId,
                        CorrelationId = submission.CorrelationId
                    }
                },
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.PomSubmissionEventFailed(
                exception,
                new PomSubmissionEventDetails(
                    envelope.EventId,
                    envelope.EventType,
                    submission?.SubjectId ?? envelope.SubjectId ?? "",
                    submission?.SchemeOrgId ?? "",
                    submission?.CompliancePeriodYear,
                    submission?.CorrelationId ?? envelope.CorrelationId ?? ""));
            throw;
        }
    }
}
