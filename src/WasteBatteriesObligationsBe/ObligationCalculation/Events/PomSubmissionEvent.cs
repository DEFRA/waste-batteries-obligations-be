using WasteBatteriesObligationsBe.Events;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Events;

// The submit service's POM event. The calculation reads the scheme and compliance year from here.
internal sealed class PomSubmissionEvent : EventEnvelope
{
    public string? SchemeOrgId { get; init; }

    public int? CompliancePeriodYear { get; init; }
}
