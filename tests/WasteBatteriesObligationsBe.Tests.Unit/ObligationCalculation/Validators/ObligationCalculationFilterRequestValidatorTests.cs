using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Validators;

public class ObligationCalculationFilterRequestValidatorTests
{
    private const string SchemeOrgId = "674a1b2c3d4e5f6789012481";

    private readonly ObligationCalculationFilterRequestValidator _validator = new();

    [Fact]
    public async Task ValidateAsync_WhenTheYearIsSet_IsValid()
    {
        // Arrange
        var request = new ObligationCalculationFilterRequest { CompliancePeriodYear = 2011 };

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(2099)]
    [InlineData(9999)]
    public async Task ValidateAsync_WhenTheYearIsACalendarYear_IsValid(int year)
    {
        // Arrange
        var request = new ObligationCalculationFilterRequest
        {
            SchemeOrgId = SchemeOrgId,
            CompliancePeriodYear = year
        };

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        // A future year is a read of stored calculations. The calculate route rejects a year after the current year.
        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheYearIsMissing_ReturnsThatError()
    {
        // Arrange
        var request = new ObligationCalculationFilterRequest { SchemeOrgId = SchemeOrgId };

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal("compliancePeriodYear", error.PropertyName);
        Assert.Equal(CalculationDataValidationMessages.CompliancePeriodYearRequired, error.ErrorMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(10000)]
    public async Task ValidateAsync_WhenTheYearIsNotACalendarYear_ReturnsThatError(int year)
    {
        // Arrange
        var request = new ObligationCalculationFilterRequest { CompliancePeriodYear = year };

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        var error = Assert.Single(result.Errors);
        Assert.Equal("compliancePeriodYear", error.PropertyName);
        Assert.Equal(CalculationDataValidationMessages.CompliancePeriodYearRange, error.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_WhenTheYearAndSchemeAreInvalid_ReturnsEveryError()
    {
        // Arrange
        var request = new ObligationCalculationFilterRequest
        {
            SchemeOrgId = "not-an-id",
            CompliancePeriodYear = 12
        };

        // Act
        var result = await _validator.ValidateAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "schemeOrgId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.SchemeOrgIdObjectId);
        Assert.Contains(
            result.Errors,
            error => error.PropertyName == "compliancePeriodYear"
                && error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearRange);
    }
}
