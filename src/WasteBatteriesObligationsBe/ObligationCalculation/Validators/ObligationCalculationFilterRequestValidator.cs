using FluentValidation;
using MongoDB.Bson;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Validators;

// Shape of a collection read. The compliance year is required. Scheme is optional.
// A future calendar year is allowed: this reads stored calculations, and a year with none is an empty list.
public sealed class ObligationCalculationFilterRequestValidator : AbstractValidator<ObligationCalculationFilterRequest>
{
    public ObligationCalculationFilterRequestValidator()
    {
        ClassLevelCascadeMode = CascadeMode.Continue;
        RuleLevelCascadeMode = CascadeMode.Continue;

        RuleFor(request => request.SchemeOrgId)
            .Must(BeAnObjectId)
            .When(request => request.SchemeOrgId is not null)
            .OverridePropertyName("schemeOrgId")
            .WithMessage(ObligationCalculationValidationMessages.SchemeOrgIdObjectId);

        RuleFor(request => request.CompliancePeriodYear)
            .NotNull()
            .OverridePropertyName("compliancePeriodYear")
            .WithMessage(CalculationDataValidationMessages.CompliancePeriodYearRequired);

        RuleFor(request => request.CompliancePeriodYear)
            .Must(year => year is int value && CalendarYear.Contains(value))
            .When(request => request.CompliancePeriodYear is not null)
            .OverridePropertyName("compliancePeriodYear")
            .WithMessage(CalculationDataValidationMessages.CompliancePeriodYearRange);
    }

    private static bool BeAnObjectId(string? value) => ObjectId.TryParse(value, out _);
}
