using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.Utils.Logging;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Events;

// Obligation calculation's handler for the submit service's POM events.
// It logs the event. A later change calculates from the scheme's current submissions for this
// scheme and year and stores the next version. A second delivery is handled again. The same
// submissions produce the same figure. Stopping that duplicate version comes later.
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
