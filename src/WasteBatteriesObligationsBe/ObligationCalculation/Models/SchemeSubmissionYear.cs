using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Models;

// Scheme, submission year, and what started the run.
// The calculate route passes a manual trigger. Event processing passes an event trigger.
// The service trims this before it is validated.
public sealed record SchemeSubmissionYear
{
    public string? SchemeOrgId { get; init; }

    public int? CompliancePeriodYear { get; init; }

    public ObligationTrigger? Trigger { get; init; }

    public SchemeSubmissionYear Trimmed() => this with
    {
        SchemeOrgId = ObjectIds.CanonicalOrOriginal(SchemeOrgId),
        Trigger = Trigger?.Trimmed()
    };
}
