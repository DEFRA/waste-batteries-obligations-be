using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.Utils.Logging;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Events;

// Obligation calculation's handler for the submit service's POM events.
// It logs the event. A later change calculates from the scheme's current submissions for this
// scheme and year. A second delivery is handled again, so that calculation sees the latest data.
internal sealed class PomSubmissionEventHandler(ILogger<PomSubmissionEventHandler> logger) : IEventHandler
{
    public IReadOnlyCollection<string> EventTypes => PomSubmissionEventTypes.All;

    public Task HandleAsync(EventEnvelope envelope, string body, CancellationToken cancellationToken)
    {
        var submission = EventEnvelopeReader.Read<PomSubmissionEvent>(body).Envelope as PomSubmissionEvent;
        logger.ReadPomSubmissionEvent(
            envelope.EventId,
            envelope.EventType,
            submission?.SubjectId ?? envelope.SubjectId ?? "",
            submission?.SchemeOrgId ?? "",
            submission?.CompliancePeriodYear,
            submission?.CorrelationId ?? envelope.CorrelationId ?? "");
        return Task.CompletedTask;
    }
}
