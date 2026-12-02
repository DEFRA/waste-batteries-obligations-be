using FluentValidation;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Filters;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

// Reads. The year is required. Scheme is optional. Current and historical versions are both returned.
public partial class ObligationCalculationService
{
    // Returns every stored version for the compliance year, latest version first within each scheme.
    // A scheme limits that to one scheme. A year, or a scheme and year, with nothing stored is an empty list.
    public async Task<IReadOnlyList<ObligationCalculationModel>> GetAsync(
        ObligationCalculationFilterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = request.Trimmed();
        await dependencies.Validators.Filter.ValidateAndThrowAsync(request, cancellationToken);

        return await dependencies.Repository.FindAsync(
            new ObligationCalculationFilter
            {
                SchemeOrgId = request.SchemeOrgId,
                CompliancePeriodYear = request.CompliancePeriodYear!.Value
            },
            cancellationToken);
    }
}
