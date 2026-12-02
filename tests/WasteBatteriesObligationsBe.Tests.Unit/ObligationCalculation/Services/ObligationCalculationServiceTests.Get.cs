using FluentValidation;
using NSubstitute;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Filters;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.ObligationCalculation.Repositories;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.Tests.Common;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Services;

public partial class ObligationCalculationServiceTests
{
    private const string ListSchemeOrgId = "674a1b2c3d4e5f6789012481";

    [Fact]
    public async Task GetAsync_WhenTheRequestIsMissing_Throws()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var service = Service(repository, new CapturingLogger<ObligationCalculationService>());

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() =>
            service.GetAsync(null!, TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("request", exception.ParamName);
        await repository.DidNotReceive().FindAsync(
            Arg.Any<ObligationCalculationFilter>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetAsync_WhenTheYearIsMissing_ThrowsValidationException()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var service = Service(repository, new CapturingLogger<ObligationCalculationService>());

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.GetAsync(
            new ObligationCalculationFilterRequest { SchemeOrgId = ListSchemeOrgId },
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        var error = Assert.Single(exception.Errors);
        Assert.Equal("compliancePeriodYear", error.PropertyName);
        Assert.Equal(CalculationDataValidationMessages.CompliancePeriodYearRequired, error.ErrorMessage);
        await repository.DidNotReceive().FindAsync(
            Arg.Any<ObligationCalculationFilter>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetAsync_WhenTheYearOrSchemeIsInvalid_ThrowsEveryValidationError()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var service = Service(repository, new CapturingLogger<ObligationCalculationService>());

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.GetAsync(
            new ObligationCalculationFilterRequest
            {
                SchemeOrgId = "  not-an-id  ",
                CompliancePeriodYear = 12
            },
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.PropertyName == "schemeOrgId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.SchemeOrgIdObjectId);
        Assert.Contains(
            exception.Errors,
            error => error.PropertyName == "compliancePeriodYear"
                && error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearRange);
        await repository.DidNotReceive().FindAsync(
            Arg.Any<ObligationCalculationFilter>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetAsync_WhenTheYearIsSet_ReadsEveryVersionForThatYear()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var service = Service(repository, new CapturingLogger<ObligationCalculationService>());
        IReadOnlyList<ObligationCalculationModel> stored = [Stored(Content(), 2), Stored(Content(), 1)];
        repository
            .FindAsync(Arg.Any<ObligationCalculationFilter>(), Arg.Any<CancellationToken>())
            .Returns(stored);

        // Act
        var calculations = await service.GetAsync(
            new ObligationCalculationFilterRequest { CompliancePeriodYear = 2011 },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(stored, calculations);
        await repository.Received(1).FindAsync(
            Arg.Is<ObligationCalculationFilter>(filter =>
                filter.SchemeOrgId == null
                && filter.CompliancePeriodYear == 2011),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetAsync_WhenTheSchemeIsSet_ReadsThatScheme()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var service = Service(repository, new CapturingLogger<ObligationCalculationService>());
        repository
            .FindAsync(Arg.Any<ObligationCalculationFilter>(), Arg.Any<CancellationToken>())
            .Returns([]);

        // Act
        var calculations = await service.GetAsync(
            new ObligationCalculationFilterRequest
            {
                SchemeOrgId = $"  {ListSchemeOrgId.ToUpperInvariant()}  ",
                CompliancePeriodYear = 2011
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(calculations);
        await repository.Received(1).FindAsync(
            Arg.Is<ObligationCalculationFilter>(filter =>
                filter.SchemeOrgId == ListSchemeOrgId
                && filter.CompliancePeriodYear == 2011),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetAsync_WhenTheSchemeIsBlank_ReadsEverySchemeForTheYear()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var service = Service(repository, new CapturingLogger<ObligationCalculationService>());
        repository
            .FindAsync(Arg.Any<ObligationCalculationFilter>(), Arg.Any<CancellationToken>())
            .Returns([]);

        // Act
        await service.GetAsync(
            new ObligationCalculationFilterRequest
            {
                SchemeOrgId = "   ",
                CompliancePeriodYear = 2011
            },
            TestContext.Current.CancellationToken);

        // Assert
        await repository.Received(1).FindAsync(
            Arg.Is<ObligationCalculationFilter>(filter =>
                filter.SchemeOrgId == null
                && filter.CompliancePeriodYear == 2011),
            Arg.Any<CancellationToken>());
    }
}
