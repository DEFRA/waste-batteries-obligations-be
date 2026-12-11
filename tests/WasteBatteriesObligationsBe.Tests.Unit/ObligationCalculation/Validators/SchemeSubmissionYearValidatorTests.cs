using Microsoft.Extensions.Options;
using MongoDB.Bson;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.Tests.Common;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Validators;

public class SchemeSubmissionYearValidatorTests
{
    private static readonly DateTime s_utc = new(2026, 11, 20, 10, 0, 1, DateTimeKind.Utc);

    private readonly SchemeSubmissionYearValidator _validator = Validator();

    [Theory]
    [InlineData("not-a-scheme")]
    [InlineData("SCHEME-123")]
    public async Task ValidateAsync_WhenTheSchemeIsAnyNonBlankText_ReturnsValid(string schemeOrgId)
    {
        // Arrange
        var request = Request(schemeOrgId, 2026, Manual());

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheRequestIsComplete_ReturnsValid()
    {
        // Arrange
        var request = Request(ObjectId.GenerateNewId().ToString(), 2026, Manual());

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task ValidateAsync_WhenSchemeAndYearAreMissing_RejectsBoth()
    {
        // Arrange
        var request = Request("  ", null, Manual());

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "schemeOrgId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.SchemeOrgIdRequired);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "compliancePeriodYear"
                && error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearRequired);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheYearIsNotACalendarYear_RejectsIt()
    {
        // Arrange
        var request = Request(ObjectId.GenerateNewId().ToString(), 10000, Manual());

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "compliancePeriodYear"
                && error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearRange);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheYearIsAfterTheCurrentYear_RejectsIt()
    {
        // Arrange
        var request = Request(ObjectId.GenerateNewId().ToString(), 2027, Manual());

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearAfterCurrent);
        Assert.DoesNotContain(
            result.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearRange);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheWindowWouldStartBeforeYear1000_RejectsIt()
    {
        // Arrange
        var request = Request(ObjectId.GenerateNewId().ToString(), 1000, Manual());

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.WindowOutsideCalendar);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheWindowIsEmpty_RejectsTheYear()
    {
        // Arrange
        var validator = Validator(windowYears: 0);
        var request = Request(ObjectId.GenerateNewId().ToString(), 2026, Manual());

        // Act
        var result = await validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.WindowOutsideCalendar);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheTriggerIsMissing_RejectsIt()
    {
        // Arrange
        var request = Request(ObjectId.GenerateNewId().ToString(), 2026, null);

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger"
                && error.ErrorMessage == ObligationCalculationValidationMessages.TriggerRequired);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheTriggerTypeIsUnknown_RejectsIt()
    {
        // Arrange
        var request = Request(ObjectId.GenerateNewId().ToString(), 2026, new ObligationTrigger { Type = "batch" });

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.type"
                && error.ErrorMessage == ObligationCalculationValidationMessages.TriggerType);
    }

    [Fact]
    public async Task ValidateAsync_WhenAnEventOmitsTheEventId_RejectsTheTrigger()
    {
        // Arrange
        var request = Request(
            ObjectId.GenerateNewId().ToString(),
            2026,
            new ObligationTrigger { Type = ObligationTrigger.Event, Actor = "someone", Reason = "because" });

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.eventId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.EventIdRequired);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.correlationId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.CorrelationIdRequired);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.actor"
                && error.ErrorMessage == ObligationCalculationValidationMessages.ActorNotAllowed);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.reason"
                && error.ErrorMessage == ObligationCalculationValidationMessages.ReasonNotAllowed);
    }

    [Fact]
    public async Task ValidateAsync_WhenAManualRunSetsAnEventId_RejectsTheTrigger()
    {
        // Arrange
        var trigger = Manual() with { EventId = "evt-1", CorrelationId = "corr-1", Reason = "  " };
        var request = Request(ObjectId.GenerateNewId().ToString(), 2026, trigger);

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.eventId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.EventIdNotAllowed);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.correlationId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.CorrelationIdNotAllowed);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "trigger.reason"
                && error.ErrorMessage == ObligationCalculationValidationMessages.ReasonRequired);
    }

    private static SchemeSubmissionYear Request(string? schemeOrgId, int? year, ObligationTrigger? trigger) => new()
    {
        SchemeOrgId = schemeOrgId,
        CompliancePeriodYear = year,
        Trigger = trigger
    };

    private static ObligationTrigger Manual() => new()
    {
        Type = ObligationTrigger.Manual,
        Actor = "obligations-service",
        Reason = "POM submission for 2026"
    };

    private static SchemeSubmissionYearValidator Validator(int windowYears = 3) =>
        new(Options.Create(new ObligationCalculationConfig
        {
            TargetPercentage = "45.00",
            WindowYears = windowYears,
            DenominatorRule = ObligationParameters.YearsWithData
        }), new FixedTime(s_utc));
}
