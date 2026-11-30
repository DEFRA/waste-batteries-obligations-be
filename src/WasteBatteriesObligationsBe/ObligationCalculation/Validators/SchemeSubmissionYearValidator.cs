using FluentValidation;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.Utils.Time;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Validators;

// Scheme, submission year, and trigger for one calculation run.
// The year cannot be after the current year, and its window has to stay inside calendar years.
// The service trims the request before this runs.
public sealed class SchemeSubmissionYearValidator : AbstractValidator<SchemeSubmissionYear>
{
    private const string CompliancePeriodYear = "compliancePeriodYear";

    private readonly int _windowYears;
    private readonly ITimeProvider _time;

    public SchemeSubmissionYearValidator(IOptions<ObligationCalculationConfig> options, ITimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        _windowYears = options.Value.WindowYears;
        _time = time;

        ClassLevelCascadeMode = CascadeMode.Continue;
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(request => request.SchemeOrgId)
            .Must(value => !string.IsNullOrWhiteSpace(value))
            .OverridePropertyName("schemeOrgId")
            .WithMessage(ObligationCalculationValidationMessages.SchemeOrgIdRequired);

        RuleFor(request => request.SchemeOrgId)
            .Must(BeAnObjectId)
            .When(request => !string.IsNullOrWhiteSpace(request.SchemeOrgId))
            .OverridePropertyName("schemeOrgId")
            .WithMessage(ObligationCalculationValidationMessages.SchemeOrgIdObjectId);

        RuleFor(request => request.CompliancePeriodYear)
            .NotNull()
            .OverridePropertyName(CompliancePeriodYear)
            .WithMessage(CalculationDataValidationMessages.CompliancePeriodYearRequired);

        When(request => request.CompliancePeriodYear is int year && CalendarYear.Contains(year), () =>
        {
            RuleFor(request => request.CompliancePeriodYear)
                .Must(year => year is int value && value <= _time.UtcNow.Year)
                .OverridePropertyName(CompliancePeriodYear)
                .WithMessage(CalculationDataValidationMessages.CompliancePeriodYearAfterCurrent);

            RuleFor(request => request.CompliancePeriodYear)
                .Must(year => year is int value && WindowStartsInRange(value))
                .When(request => request.CompliancePeriodYear is int value && value <= _time.UtcNow.Year)
                .OverridePropertyName(CompliancePeriodYear)
                .WithMessage(CalculationDataValidationMessages.WindowOutsideCalendar);
        });

        RuleFor(request => request.CompliancePeriodYear)
            .Must(year => year is int value && CalendarYear.Contains(value))
            .When(request => request.CompliancePeriodYear is not null)
            .OverridePropertyName(CompliancePeriodYear)
            .WithMessage(CalculationDataValidationMessages.CompliancePeriodYearRange);

        RuleFor(request => request.Trigger)
            .NotNull()
            .OverridePropertyName("trigger")
            .WithMessage(ObligationCalculationValidationMessages.TriggerRequired)
            .DependentRules(() =>
            {
                RuleFor(request => request.Trigger!.Type)
                    .Must(type => type is ObligationTrigger.Event or ObligationTrigger.Manual)
                    .OverridePropertyName("trigger.type")
                    .WithMessage(ObligationCalculationValidationMessages.TriggerType);

                When(request => request.Trigger!.Type == ObligationTrigger.Event, () =>
                {
                    Required(RuleFor(request => request.Trigger!.EventId), ObligationCalculationValidationMessages.EventIdRequired)
                        .OverridePropertyName("trigger.eventId");
                    Required(RuleFor(request => request.Trigger!.CorrelationId), ObligationCalculationValidationMessages.CorrelationIdRequired)
                        .OverridePropertyName("trigger.correlationId");
                    RuleFor(request => request.Trigger!.Actor)
                        .Must(string.IsNullOrEmpty)
                        .OverridePropertyName("trigger.actor")
                        .WithMessage(ObligationCalculationValidationMessages.ActorNotAllowed);
                    RuleFor(request => request.Trigger!.Reason)
                        .Must(string.IsNullOrEmpty)
                        .OverridePropertyName("trigger.reason")
                        .WithMessage(ObligationCalculationValidationMessages.ReasonNotAllowed);
                });

                When(request => request.Trigger!.Type == ObligationTrigger.Manual, () =>
                {
                    Required(RuleFor(request => request.Trigger!.Actor), ObligationCalculationValidationMessages.ActorRequired)
                        .OverridePropertyName("trigger.actor");
                    Required(RuleFor(request => request.Trigger!.Reason), ObligationCalculationValidationMessages.ReasonRequired)
                        .OverridePropertyName("trigger.reason");
                    RuleFor(request => request.Trigger!.EventId)
                        .Must(string.IsNullOrEmpty)
                        .OverridePropertyName("trigger.eventId")
                        .WithMessage(ObligationCalculationValidationMessages.EventIdNotAllowed);
                    RuleFor(request => request.Trigger!.CorrelationId)
                        .Must(string.IsNullOrEmpty)
                        .OverridePropertyName("trigger.correlationId")
                        .WithMessage(ObligationCalculationValidationMessages.CorrelationIdNotAllowed);
                });
            });
    }

    private static IRuleBuilderOptions<T, string?> Required<T>(IRuleBuilder<T, string?> rule, string message) =>
        rule.Must(value => !string.IsNullOrWhiteSpace(value))
            .WithMessage(message);

    private static bool BeAnObjectId(string? value) => ObjectId.TryParse(value, out _);

    private bool WindowStartsInRange(int submissionYear)
    {
        if (_windowYears < 1)
        {
            return false;
        }

        var oldest = submissionYear - (long)_windowYears + 1;
        return oldest >= CalendarYear.Minimum;
    }
}
