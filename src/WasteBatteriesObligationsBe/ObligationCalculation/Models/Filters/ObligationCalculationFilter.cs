namespace WasteBatteriesObligationsBe.ObligationCalculation.Models.Filters;

// Filters for a repository read, the year is always set. Scheme is set only when the caller asked for one scheme.
// Returns the current version and every earlier version.
public sealed record ObligationCalculationFilter
{
    public string? SchemeOrgId { get; init; }

    public int CompliancePeriodYear { get; init; }
}
