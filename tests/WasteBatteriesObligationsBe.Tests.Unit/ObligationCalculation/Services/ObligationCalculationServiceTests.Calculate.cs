using FluentValidation;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Repositories;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Tests.Common;
using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Services;

public partial class ObligationCalculationServiceTests
{
    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheCurrentYearHasNoSubmissions_SkipsThatYear()
    {
        // Arrange
        // 1 January 2027. A 2025 change is inside 2025, 2026 and 2027.
        // 2027 has no submissions, so only 2025 and 2026 are stored.
        // 2025: (4,000 + 5,000 + 6,000) ÷ 3 × 45% = 2,250.000
        // 2026: (5,000 + 6,000 + 7,000) ÷ 3 × 45% = 2,700.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var repository = Substitute.For<IObligationCalculationRepository>();
        var logger = new CapturingLogger<ObligationCalculationService>();
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2023, "1000.000"),
            ..Quarters(schemeOrgId, 2024, "1250.000"),
            ..Quarters(schemeOrgId, 2025, "1500.000"),
            ..Quarters(schemeOrgId, 2026, "1750.000")
        ]);
        var service = SubmissionYearService(
            submissions,
            logger,
            repository,
            utcNow: new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2025, ManualTrigger(2025)),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([2025, 2026], calculations.Select(calculation => calculation.CompliancePeriodYear).ToArray());
        Assert.Equal("2250.000", calculations[0].ObligationTonnes);
        Assert.Equal("2700.000", calculations[1].ObligationTonnes);
        Assert.All(calculations, calculation =>
        {
            Assert.Equal(3, calculation.Parameters.WindowYearsInConfig);
            Assert.Equal(3, calculation.Parameters.WindowYearsForCalc);
        });
        Assert.Equal([2023, 2024, 2025], calculations[0].PlacedOnMarketByYear.Select(year => year.Year).ToArray());
        Assert.Equal([2024, 2025, 2026], calculations[1].PlacedOnMarketByYear.Select(year => year.Year).ToArray());
        await repository.DidNotReceive().FindCurrentAsync(schemeOrgId, 2027, Arg.Any<CancellationToken>());
        var entry = Assert.Single(logger.Entries, logged => logged.EventId.Id == 11);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(
            $"No submissions for scheme {schemeOrgId} compliance year 2027, so no calculation was stored",
            entry.Message);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenOnlyTheCurrentYearHasNoSubmissions_StoresNothing()
    {
        // Arrange
        // 1 January 2027, and the request is for 2027. 2025 and 2026 are filed. 2027 is not.
        // The 2027 window is not empty, and 2027 itself has no submissions, so nothing is stored.
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var logger = new CapturingLogger<ObligationCalculationService>();
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2025, "1000.000"),
            ..Quarters(schemeOrgId, 2026, "1250.000")
        ]);
        var service = SubmissionYearService(
            submissions,
            logger,
            unitOfWork: unitOfWork,
            utcNow: new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2027, ManualTrigger(2027)),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(calculations);
        await unitOfWork.DidNotReceive().ExecuteAsync(
            Arg.Any<Func<IMongoTransaction, CancellationToken, Task<List<ObligationCalculationModel>>>>(),
            Arg.Any<CancellationToken>());
        var entry = Assert.Single(logger.Entries, logged => logged.EventId.Id == 11);
        Assert.Equal(LogLevel.Information, entry.Level);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheCurrentYearIsAZeroReturn_StoresThatYear()
    {
        // Arrange
        // 1 January 2027, and 2027 was filed with nil tonnage. That is a submission, so 2027 is stored.
        // 0 ÷ 1 × 45% = 0.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var logger = new CapturingLogger<ObligationCalculationService>();
        var submissions = ClientReturning(Quarters(schemeOrgId, 2027, "0.000"));
        var service = SubmissionYearService(
            submissions,
            logger,
            utcNow: new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2027, ManualTrigger(2027)),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal(2027, calculation.CompliancePeriodYear);
        Assert.Equal("0.000", calculation.ObligationTonnes);
        Assert.Equal(3, calculation.Parameters.WindowYearsInConfig);
        Assert.Equal(1, calculation.Parameters.WindowYearsForCalc);
        Assert.Equal(4, calculation.PlacedOnMarketByYear.Single(year => year.Year == 2027).QuartersOfData);
        Assert.DoesNotContain(logger.Entries, logged => logged.EventId.Id == 11);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheComplianceYearHasTwoQuarters_AnnualisesOnlyThatYear()
    {
        // Arrange
        // 2024 has 3 quarters and is not scaled. 2026 is multiplied by 2.
        // (4,000 + 2,000 + 8,000) ÷ 3 × 45% = 2,100.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(
        [
            Document(schemeOrgId, 2024, PomSubmissionDocument.Quarter1, "4000.000"),
            Document(schemeOrgId, 2024, PomSubmissionDocument.Quarter2, "0.000"),
            Document(schemeOrgId, 2024, PomSubmissionDocument.Quarter3, "0.000"),
            ..Quarters(schemeOrgId, 2025, "500.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter1, "4000.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter2, "0.000")
        ]);
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("2100.000", calculation.ObligationTonnes);
        var placed = calculation.PlacedOnMarketByYear;
        Assert.Equal(("4000.000", 3, "4000.000", false), YearFigures(placed[0]));
        Assert.Equal(("2000.000", 4, "2000.000", false), YearFigures(placed[1]));
        Assert.Equal(("4000.000", 2, "8000.000", true), YearFigures(placed[2]));
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheComplianceYearHasThreeQuarters_RoundsTheStoredFigures()
    {
        // Arrange
        // 1,000 × 4 ÷ 3 recurs. The stored annualised figure is 1,333.333.
        // The obligation uses the unrounded value: (4,000 + 5,000 + 1,333.333...) ÷ 3 × 45% = 1,550.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2024, "1000.000"),
            ..Quarters(schemeOrgId, 2025, "1250.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter1, "1000.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter2, "0.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter3, "0.000")
        ]);
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("1550.000", calculation.ObligationTonnes);
        Assert.Equal(("1000.000", 3, "1333.333", true), YearFigures(calculation.PlacedOnMarketByYear[2]));
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheComplianceYearIsAZeroPartialReturn_MarksItAsAnEstimate()
    {
        // Arrange
        // 0 × 4 ÷ 3 is still 0. Three quarters means the year is an estimate.
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(
        [
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter1, "0.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter2, "0.000"),
            Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter3, "0.000")
        ]);
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("0.000", calculation.ObligationTonnes);
        Assert.Equal(("0.000", 3, "0.000", true), YearFigures(calculation.PlacedOnMarketByYear[2]));
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenAnEarlierYearIsMissing_DividesByTheYearsWithData()
    {
        // Arrange
        // 2024 has no submission, so it is not a year with data. (2,000 + 8,000) ÷ 2 × 45% = 2,250.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2025, "500.000"),
            ..Quarters(schemeOrgId, 2026, "2000.000")
        ]);
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("2250.000", calculation.ObligationTonnes);
        Assert.Equal(3, calculation.Parameters.WindowYearsInConfig);
        Assert.Equal(2, calculation.Parameters.WindowYearsForCalc);
        Assert.Equal(("0.000", 0, "0.000", false), YearFigures(calculation.PlacedOnMarketByYear[0]));
        Assert.Empty(calculation.PlacedOnMarketByYear[0].SourceSubmissionIds);
        Assert.Equal(("2000.000", 4, "2000.000", false), YearFigures(calculation.PlacedOnMarketByYear[1]));
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenAnEarlierYearIsAZeroReturn_CountsThatYear()
    {
        // Arrange
        // 2024 was filed with nil tonnage, so the calculation divides by 3.
        // (0 + 2,000 + 8,000) ÷ 3 × 45% = 1,500.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2024, "0.000"),
            ..Quarters(schemeOrgId, 2025, "500.000"),
            ..Quarters(schemeOrgId, 2026, "2000.000")
        ]);
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("1500.000", calculation.ObligationTonnes);
        Assert.Equal(3, calculation.Parameters.WindowYearsInConfig);
        Assert.Equal(3, calculation.Parameters.WindowYearsForCalc);
        Assert.Equal(("0.000", 4, "0.000", false), YearFigures(calculation.PlacedOnMarketByYear[0]));
        Assert.NotEmpty(calculation.PlacedOnMarketByYear[0].SourceSubmissionIds);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTwoSubmissionsShareAQuarter_CountsTheQuarterOnce()
    {
        // Arrange
        // Two members file Quarter 1. 600 + 400 is 1,000 tonnes and one quarter, so the year scales by 4.
        // 4,000 × 45% = 1,800.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var first = Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter1, "600.000") with
        {
            MemberOrgId = ObjectId.GenerateNewId().ToString(),
            TonnageEntries =
            [
                new PomSubmissionTonnage { Tonnes = "600.000" },
                new PomSubmissionTonnage { Tonnes = "400.000" }
            ]
        };
        var second = Document(schemeOrgId, 2026, PomSubmissionDocument.Quarter1, "0.000") with
        {
            MemberOrgId = ObjectId.GenerateNewId().ToString()
        };
        var service = SubmissionYearService(ClientReturning([first, second]));

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("1800.000", calculation.ObligationTonnes);
        Assert.Equal(("1000.000", 1, "4000.000", true), YearFigures(calculation.PlacedOnMarketByYear[2]));
        Assert.Equal([first.Id, second.Id], calculation.PlacedOnMarketByYear[2].SourceSubmissionIds);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheConfiguredTargetIs50Percent_UsesThatPercentage()
    {
        // Arrange
        // One year of 1,000 tonnes. 1,000 × 50% = 500.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var service = SubmissionYearService(
            ClientReturning(Quarters(schemeOrgId, 2026, "250.000")),
            targetPercentage: "50.00");

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal("500.000", calculation.ObligationTonnes);
        Assert.Equal("50.00", calculation.Parameters.Target.Value);
        Assert.Equal(3, calculation.Parameters.WindowYearsInConfig);
        Assert.Equal(1, calculation.Parameters.WindowYearsForCalc);
        Assert.Equal(3, calculation.PlacedOnMarketByYear.Count);
    }
}
