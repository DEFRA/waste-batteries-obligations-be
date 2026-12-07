using FluentValidation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.ObligationCalculation.Mapping;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Repositories;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Tests.Common;
using WasteBatteriesObligationsBe.Utils.Mongo;
using WasteBatteriesObligationsBe.Utils.Time;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Services;

public partial class ObligationCalculationServiceTests
{
    private static readonly DateTime s_utc = new DateTime(2026, 11, 20, 10, 0, 1, DateTimeKind.Utc);

    private static ObligationCalculationService Service(
        IObligationCalculationRepository repository,
        CapturingLogger<ObligationCalculationService> logger,
        IUnitOfWork? unitOfWork = null,
        ITimeProvider? time = null,
        ObligationCalculationConfig? config = null,
        IValidator<CalculationData>? calculationDataValidator = null,
        IPomSubmissionClient? submissions = null)
    {
        var options = Options.Create(config ?? CalculationConfig());
        var clock = time ?? new FixedTime(s_utc);
        return new(
            new ObligationCalculationDependencies(
                repository,
                unitOfWork ?? Substitute.For<IUnitOfWork>(),
                new ObligationCalculationMapper(),
                new ObligationCalculationValidators(
                    new ObligationCalculationBaseValidator(),
                    calculationDataValidator ?? new CalculationDataValidator(options),
                    new SchemeSubmissionYearValidator(options, clock),
                    new ObligationCalculationFilterRequestValidator()),
                options,
                submissions ?? Substitute.For<IPomSubmissionClient>()),
            clock,
            logger);
    }

    private static ObligationCalculationConfig CalculationConfig(
        string targetPercentage = "45.00",
        int windowYears = 3) => new()
    {
        TargetPercentage = targetPercentage,
        WindowYears = windowYears,
        DenominatorRule = ObligationParameters.YearsWithData
    };

    private static IUnitOfWork TransactionFor<T>(IClientSessionHandle session)
    {
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var transaction = Substitute.For<IMongoTransaction>();
        transaction.Session.Returns(session);
        unitOfWork
            .ExecuteAsync(
                Arg.Any<Func<IMongoTransaction, CancellationToken, Task<T>>>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var work = call.Arg<Func<IMongoTransaction, CancellationToken, Task<T>>>();
                return work(transaction, CancellationToken.None);
            });
        return unitOfWork;
    }

    private static ObligationCalculationModel Stored(ObligationCalculationBase content, int version) =>
        new(content, ObjectId.GenerateNewId().ToString(), s_utc, version);

    private static ObligationCalculationBase Content(string tonnes = "2100.500") => new()
    {
        SchemeOrgId = ObjectId.GenerateNewId().ToString(),
        SchemeName = "IronWave Compliance",
        CompliancePeriodYear = 2026,
        ObligationTonnes = tonnes,
        PlacedOnMarketByYear =
        [
            new PlacedOnMarketYear { Year = 2024, Tonnes = "0.000", QuartersOfData = 0, AnnualisedTonnes = "0.000" },
            new PlacedOnMarketYear { Year = 2025, Tonnes = "4000.000", QuartersOfData = 4, AnnualisedTonnes = "4000.000" },
            new PlacedOnMarketYear
            {
                Year = 2026,
                Tonnes = "1000.000",
                QuartersOfData = 3,
                AnnualisedTonnes = "1333.333",
                IsAnnualisedEstimate = true
            }
        ],
        Parameters = new ObligationParameters
        {
            Target = new ObligationTarget { Type = ObligationTarget.Percentage, Value = "45.00" },
            WindowYearsInConfig = 3,
            WindowYearsForCalc = 2,
            DenominatorRule = ObligationParameters.YearsWithData
        },
        Trigger = new ObligationTrigger
        {
            Type = ObligationTrigger.Event,
            EventId = "evt-1009",
            CorrelationId = "corr-1009"
        }
    };

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheSaveFails_LogsTheError()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var failure = new InvalidOperationException("database unavailable");
        var unitOfWork = Substitute.For<IUnitOfWork>();
        unitOfWork
            .ExecuteAsync(
                Arg.Any<Func<IMongoTransaction, CancellationToken, Task<List<ObligationCalculationModel>>>>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);
        var logger = new CapturingLogger<ObligationCalculationService>();
        var service = SubmissionYearService(
            ClientReturning(Quarters(schemeOrgId, 2026, "1500.000")),
            logger,
            unitOfWork: unitOfWork);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(Act);
        Assert.Same(failure, exception);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(6, entry.EventId.Id);
        Assert.Equal("Failed to save obligation calculation", entry.Message);
    }

    private static SchemeSubmissionYear Request(string? schemeOrgId, int? year, ObligationTrigger? trigger) => new()
    {
        SchemeOrgId = schemeOrgId,
        CompliancePeriodYear = year,
        Trigger = trigger
    };
    private static ObligationTrigger ManualTrigger(int year = 2026) => new()
    {
        Type = ObligationTrigger.Manual,
        Actor = "obligations-service",
        Reason = $"POM submission for {year.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
    };
    private static ObligationTrigger EventTrigger() => new()
    {
        Type = ObligationTrigger.Event,
        EventId = "evt-1009",
        CorrelationId = "corr-1009"
    };
    private static ObligationCalculationService SubmissionYearService(
        IPomSubmissionClient submissions,
        CapturingLogger<ObligationCalculationService>? logger = null,
        IObligationCalculationRepository? repository = null,
        IUnitOfWork? unitOfWork = null,
        DateTime? utcNow = null,
        int windowYears = 3,
        string targetPercentage = "45.00") =>
        Service(
            repository ?? Substitute.For<IObligationCalculationRepository>(),
            logger ?? new CapturingLogger<ObligationCalculationService>(),
            unitOfWork ?? TransactionFor<List<ObligationCalculationModel>>(Substitute.For<IClientSessionHandle>()),
            new FixedTime(utcNow ?? s_utc),
            CalculationConfig(targetPercentage, windowYears),
            submissions: submissions);
    private static (string Tonnes, int Quarters, string Annualised, bool IsAnnualised) YearFigures(PlacedOnMarketYear year) =>
        (year.Tonnes, year.QuartersOfData, year.AnnualisedTonnes, year.IsAnnualisedEstimate);
    private static IPomSubmissionClient ClientReturning(IEnumerable<PomSubmissionDocument> documents)
    {
        var all = documents.ToList();
        var client = Substitute.For<IPomSubmissionClient>();
        client.ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<PomSubmissionQuery>();
                var years = query.CompliancePeriodYears ?? [];
                var items = all.Where(document => years.Contains(document.CompliancePeriodYear)).ToList();
                return Page(items, query.PageNumber ?? 1, hasNextPage: false);
            });
        return client;
    }

    private static PomSubmissionPage Page(List<PomSubmissionDocument> items, int pageNumber, bool hasNextPage) => new()
    {
        Items = items,
        PageNumber = pageNumber,
        PageSize = Math.Max(items.Count, 1),
        TotalCount = items.Count,
        HasNextPage = hasNextPage
    };
    private static List<PomSubmissionDocument> Years(string schemeOrgId, int fromYear, int toYear, string tonnesEach)
    {
        var documents = new List<PomSubmissionDocument>();
        for (var year = fromYear; year <= toYear; year++)
        {
            documents.AddRange(Quarters(schemeOrgId, year, tonnesEach));
        }

        return documents;
    }

    private static List<PomSubmissionDocument> Quarters(string schemeOrgId, int year, string tonnesEach) =>
        PomSubmissionDocument.Quarters
            .Select(quarter => Document(schemeOrgId, year, quarter, tonnesEach))
            .ToList();
    private static PomSubmissionDocument Document(string schemeOrgId, int year, string quarter, string tonnes) => new()
    {
        Id = ObjectId.GenerateNewId().ToString(),
        SchemeOrgId = schemeOrgId,
        CompliancePeriodYear = year,
        CompliancePeriodQuarter = quarter,
        TonnageEntries = [new PomSubmissionTonnage { Tonnes = tonnes }]
    };
}
