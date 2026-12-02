using Microsoft.AspNetCore.Mvc;
using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;

// Filters for the collection GET. The year is required. A scheme narrows that year to one scheme.
// Every version is returned.
// Query names are the public filter names. The list endpoint binds this type with AsParameters.
// ObligationCalculationFilter is the same filters after trimming.
public sealed record ObligationCalculationFilterRequest
{
    [FromQuery(Name = "schemeOrgId")]
    public string? SchemeOrgId { get; init; }

    [FromQuery(Name = "compliancePeriodYear")]
    public int? CompliancePeriodYear { get; init; }

    public ObligationCalculationFilterRequest Trimmed() => this with
    {
        SchemeOrgId = ObjectIds.CanonicalOrNull(SchemeOrgId)
    };
}
