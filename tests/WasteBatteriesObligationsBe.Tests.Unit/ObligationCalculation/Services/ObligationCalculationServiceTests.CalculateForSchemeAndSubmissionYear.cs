using FluentValidation;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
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
    private static readonly int[] Years2024To2026 = [2024, 2025, 2026];

    private static readonly int[] Years2022To2026 = [2022, 2023, 2024, 2025, 2026];

    private static readonly int[] Years2021To2025 = [2021, 2022, 2023, 2024, 2025];

    private static readonly int[] Years2024To2027 = [2024, 2025, 2026, 2027];

    private static readonly int[] Year2025 = [2025];

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheSubmissionYearIsTheCurrentYear_RequestsTheWindowAndStoresOneCalculation()
    {
        // Arrange
        // Current year 2026, window 3. Submissions are 2024-2026. One calculation for 2026.
        // (4,000 + 5,000 + 6,000) ÷ 3 × 45% = 2,250.000
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var otherScheme = ObjectId.GenerateNewId().ToString();
        var foreign = Quarters(otherScheme, 2026, "9.000");
        var outsideWindow = Document(schemeOrgId, 2020, PomSubmissionDocument.Quarter1, "1.000");
        var submissions = Substitute.For<IPomSubmissionClient>();
        submissions.ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>())
            .Returns(new PomSubmissionPage
            {
                Items =
                [
                    ..Quarters(schemeOrgId, 2024, "1000.000"),
                    ..Quarters(schemeOrgId, 2025, "1250.000"),
                    ..Quarters(schemeOrgId, 2026, "1500.000"),
                    ..foreign,
                    outsideWindow
                ],
                PageNumber = 1,
                PageSize = 20,
                TotalCount = 17,
                HasNextPage = false
            });
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal(2026, calculation.CompliancePeriodYear);
        Assert.Equal("2250.000", calculation.ObligationTonnes);
        Assert.Equal(ObligationTrigger.Manual, calculation.Trigger.Type);
        Assert.Equal("obligations-service", calculation.Trigger.Actor);
        Assert.Equal(ManualTrigger().Reason, calculation.Trigger.Reason);
        Assert.Equal(1, calculation.Version);
        Assert.Null(calculation.Trigger.EventId);
        Assert.Null(calculation.Trigger.CorrelationId);
        Assert.Equal([2024, 2025, 2026], calculation.PlacedOnMarketByYear.Select(year => year.Year).ToArray());
        Assert.All(calculation.PlacedOnMarketByYear, year => Assert.Equal(4, year.QuartersOfData));
        var sourceIds = calculation.PlacedOnMarketByYear.SelectMany(year => year.SourceSubmissionIds).ToHashSet();
        Assert.Equal(12, sourceIds.Count);
        Assert.DoesNotContain(foreign[0].Id, sourceIds);
        Assert.DoesNotContain(outsideWindow.Id, sourceIds);
        await submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.SchemeOrgId == schemeOrgId
                && query.ReturnCurrentOnly == true
                && query.PageNumber == 1
                && query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(Years2024To2026)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenAnEarlierYearIsSubmitted_CalculatesEachAffectedYear()
    {
        // Arrange
        // 2024 is inside the windows for 2024, 2025 and 2026. Those calculations need 2022-2026.
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2022, "250.000"),
            ..Quarters(schemeOrgId, 2023, "500.000"),
            ..Quarters(schemeOrgId, 2024, "1000.000"),
            ..Quarters(schemeOrgId, 2025, "1250.000"),
            ..Quarters(schemeOrgId, 2026, "1500.000")
        ]);
        var logger = new CapturingLogger<ObligationCalculationService>();
        var unitOfWork = TransactionFor<List<ObligationCalculationModel>>(Substitute.For<IClientSessionHandle>());
        var service = SubmissionYearService(submissions, logger, unitOfWork: unitOfWork);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request($"  {schemeOrgId.ToUpperInvariant()}  ", 2024, ManualTrigger(2024)),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([2024, 2025, 2026], calculations.Select(calculation => calculation.CompliancePeriodYear).ToArray());
        Assert.Equal("1050.000", calculations[0].ObligationTonnes);
        Assert.Equal("1650.000", calculations[1].ObligationTonnes);
        Assert.Equal("2250.000", calculations[2].ObligationTonnes);
        Assert.Equal([2022, 2023, 2024], calculations[0].PlacedOnMarketByYear.Select(year => year.Year).ToArray());
        Assert.Equal([2024, 2025, 2026], calculations[2].PlacedOnMarketByYear.Select(year => year.Year).ToArray());
        Assert.All(calculations, calculation =>
        {
            Assert.Equal(ObligationTrigger.Manual, calculation.Trigger.Type);
            Assert.Equal(ManualTrigger(2024).Reason, calculation.Trigger.Reason);
            Assert.Equal(schemeOrgId, calculation.SchemeOrgId);
        });
        Assert.Equal(3, logger.Entries.Count(entry => entry.EventId.Id == 4));
        await unitOfWork.Received(1).ExecuteAsync(
            Arg.Any<Func<IMongoTransaction, CancellationToken, Task<List<ObligationCalculationModel>>>>(),
            Arg.Any<CancellationToken>());
        await submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.SchemeOrgId == schemeOrgId
                && query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(Years2022To2026)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheChangeIsOutsideTheLatestWindow_StopsBeforeTheCurrentYear()
    {
        // Arrange
        // A 2023 change is inside 2023, 2024 and 2025. The 2026 window starts at 2024.
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(Years(schemeOrgId, 2021, 2026, "1.000"));
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2023, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([2023, 2024, 2025], calculations.Select(calculation => calculation.CompliancePeriodYear).ToArray());
        await submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(Years2021To2025)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheCurrentYearMovesOn_CalculatesUpToThatYear()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(Years(schemeOrgId, 2024, 2027, "1.000"));
        var service = SubmissionYearService(
            submissions,
            utcNow: new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc));

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([2026, 2027], calculations.Select(calculation => calculation.CompliancePeriodYear).ToArray());
        await submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(Years2024To2027)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheWindowIsOneYear_CalculatesOnlyThatYear()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(Years(schemeOrgId, 2024, 2026, "1.000"));
        var service = SubmissionYearService(submissions, windowYears: 1);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2025, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal(2025, calculation.CompliancePeriodYear);
        Assert.Equal([2025], calculation.PlacedOnMarketByYear.Select(year => year.Year).ToArray());
        await submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(Year2025)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheListIsPaged_ReadsEveryPage()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = Substitute.For<IPomSubmissionClient>();
        submissions.ListAsync(
                Arg.Is<PomSubmissionQuery>(query => query.PageNumber == 1),
                Arg.Any<CancellationToken>())
            .Returns(Page(Quarters(schemeOrgId, 2026, "1500.000"), pageNumber: 1, hasNextPage: true));
        submissions.ListAsync(
                Arg.Is<PomSubmissionQuery>(query => query.PageNumber == 2),
                Arg.Any<CancellationToken>())
            .Returns(Page(
                [..Quarters(schemeOrgId, 2024, "1000.000"), ..Quarters(schemeOrgId, 2025, "1250.000")],
                pageNumber: 2,
                hasNextPage: false));
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("2250.000", Assert.Single(calculations).ObligationTonnes);
        await submissions.DidNotReceive().ListAsync(
            Arg.Is<PomSubmissionQuery>(query => query.PageNumber == 3),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheNextPageRepeatsTheLastPage_Stops()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var firstPage = Quarters(schemeOrgId, 2026, "1000.000");
        var submissions = Substitute.For<IPomSubmissionClient>();
        submissions.ListAsync(
                Arg.Is<PomSubmissionQuery>(query => query.PageNumber == 1),
                Arg.Any<CancellationToken>())
            .Returns(Page(firstPage, pageNumber: 1, hasNextPage: true));
        submissions.ListAsync(
                Arg.Is<PomSubmissionQuery>(query => query.PageNumber == 2),
                Arg.Any<CancellationToken>())
            .Returns(Page(firstPage, pageNumber: 1, hasNextPage: true));
        var service = SubmissionYearService(submissions);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal(4, Assert.Single(calculation.PlacedOnMarketByYear, year => year.Year == 2026).QuartersOfData);
        await submissions.DidNotReceive().ListAsync(
            Arg.Is<PomSubmissionQuery>(query => query.PageNumber == 3),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenAYearInTheRangeHasNoSubmissions_StoresTheYearsThatDo()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var submissions = ClientReturning(Quarters(schemeOrgId, 2026, "1500.000"));
        var logger = new CapturingLogger<ObligationCalculationService>();
        var service = SubmissionYearService(submissions, logger);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2024, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal(2026, calculation.CompliancePeriodYear);
        Assert.Equal("2700.000", calculation.ObligationTonnes);
        Assert.Equal(0, calculation.PlacedOnMarketByYear[0].QuartersOfData);
        Assert.Equal(0, calculation.PlacedOnMarketByYear[1].QuartersOfData);
        Assert.Equal(4, calculation.PlacedOnMarketByYear[2].QuartersOfData);
        Assert.Equal(
            [
                $"No current submissions in the window for scheme {schemeOrgId} compliance year 2024, so no calculation was stored",
                $"No current submissions in the window for scheme {schemeOrgId} compliance year 2025, so no calculation was stored"
            ],
            logger.Entries.Where(entry => entry.EventId.Id == 10).Select(entry => entry.Message).ToArray());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenThereAreNoSubmissions_RejectsTheRequest()
    {
        // Arrange
        var repository = Substitute.For<IObligationCalculationRepository>();
        var submissions = Substitute.For<IPomSubmissionClient>();
        submissions.ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>())
            .Returns(Page([], pageNumber: 1, hasNextPage: false));
        var service = SubmissionYearService(submissions, repository: repository);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(ObjectId.GenerateNewId().ToString(), 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.NoCurrentSubmissions);
        await repository.DidNotReceive().FindCurrentAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenALaterYearIsInvalid_DoesNotStoreTheEarlierYears()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var unitOfWork = Substitute.For<IUnitOfWork>();
        var badYear = Quarters(schemeOrgId, 2026, "1500.000");
        badYear[0] = badYear[0] with { TonnageEntries = [new PomSubmissionTonnage { Tonnes = "1.5" }] };
        var submissions = ClientReturning(
        [
            ..Quarters(schemeOrgId, 2024, "1000.000"),
            ..Quarters(schemeOrgId, 2025, "1250.000"),
            ..badYear
        ]);
        var logger = new CapturingLogger<ObligationCalculationService>();
        var service = SubmissionYearService(submissions, logger, unitOfWork: unitOfWork);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2024, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage.Contains(CalculationDataValidationMessages.TonnesFormat, StringComparison.Ordinal));
        await unitOfWork.DidNotReceive().ExecuteAsync(
            Arg.Any<Func<IMongoTransaction, CancellationToken, Task<List<ObligationCalculationModel>>>>(),
            Arg.Any<CancellationToken>());
        Assert.Contains(logger.Entries, entry => entry.EventId.Id == 8);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenASubmissionIsInAFutureYear_RejectsTheRequest()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var repository = Substitute.For<IObligationCalculationRepository>();
        var submissions = Substitute.For<IPomSubmissionClient>();
        submissions.ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>())
            .Returns(Page(
                [..Quarters(schemeOrgId, 2026, "1500.000"), Document(schemeOrgId, 2027, PomSubmissionDocument.Quarter1, "1.000")],
                pageNumber: 1,
                hasNextPage: false));
        var logger = new CapturingLogger<ObligationCalculationService>();
        var service = SubmissionYearService(submissions, logger, repository);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.SubmissionYearInTheFuture);
        await repository.DidNotReceive().FindCurrentAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.Contains(logger.Entries, entry => entry.EventId.Id == 8);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheSubmissionYearIsAfterTheCurrentYear_RejectsIt()
    {
        // Arrange
        var submissions = Substitute.For<IPomSubmissionClient>();
        var service = SubmissionYearService(submissions);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(ObjectId.GenerateNewId().ToString(), 2027, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearAfterCurrent);
        await submissions.DidNotReceive().ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheWindowWouldStartBeforeYear1000_RejectsIt()
    {
        // Arrange
        var submissions = Substitute.For<IPomSubmissionClient>();
        var service = SubmissionYearService(submissions);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(ObjectId.GenerateNewId().ToString(), 1000, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == CalculationDataValidationMessages.WindowOutsideCalendar);
        await submissions.DidNotReceive().ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenSchemeAndYearAreMissing_RejectsBoth()
    {
        // Arrange
        var submissions = Substitute.For<IPomSubmissionClient>();
        var service = SubmissionYearService(submissions);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request("  ", null, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.PropertyName == "schemeOrgId"
                && error.ErrorMessage == ObligationCalculationValidationMessages.SchemeOrgIdRequired);
        Assert.Contains(
            exception.Errors,
            error => error.PropertyName == "compliancePeriodYear"
                && error.ErrorMessage == CalculationDataValidationMessages.CompliancePeriodYearRequired);
        await submissions.DidNotReceive().ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheSchemeIsNotAnObjectId_RejectsIt()
    {
        // Arrange
        var service = SubmissionYearService(Substitute.For<IPomSubmissionClient>());

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request("not-a-scheme", 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == ObligationCalculationValidationMessages.SchemeOrgIdObjectId);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheYearAlreadyHasACalculation_StoresTheNextVersionForTheSuppliedTrigger()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var repository = Substitute.For<IObligationCalculationRepository>();
        var session = Substitute.For<IClientSessionHandle>();
        var current = Stored(Content() with { SchemeOrgId = schemeOrgId }, 1);
        repository
            .FindCurrentAsync(schemeOrgId, 2026, Arg.Any<CancellationToken>())
            .Returns(current);
        repository
            .SupersedeCurrentAsync(session, current.Id, s_utc, Arg.Any<CancellationToken>())
            .Returns(true);
        var submissions = ClientReturning(Quarters(schemeOrgId, 2026, "1500.000"));
        var trigger = EventTrigger();
        var service = SubmissionYearService(
            submissions,
            repository: repository,
            unitOfWork: TransactionFor<List<ObligationCalculationModel>>(session));

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, trigger),
            TestContext.Current.CancellationToken);

        // Assert
        var calculation = Assert.Single(calculations);
        Assert.Equal(2, calculation.Version);
        Assert.Equal(current.Id, calculation.SupersedesCalculationId);
        Assert.Equal(ObligationTrigger.Event, calculation.Trigger.Type);
        Assert.Equal(trigger.EventId, calculation.Trigger.EventId);
        Assert.Equal(trigger.CorrelationId, calculation.Trigger.CorrelationId);
        Assert.Null(calculation.Trigger.Actor);
        Assert.Null(calculation.Trigger.Reason);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenALaterSaveConflicts_StoresNoneOfTheRun()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var session = Substitute.For<IClientSessionHandle>();
        var repository = Substitute.For<IObligationCalculationRepository>();
        var creates = 0;
        repository
            .CreateAsync(session, Arg.Any<ObligationCalculationModel>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                creates++;
                if (creates == 2)
                {
                    throw new DuplicateKeyOnSaveException(new Exception("duplicate"));
                }

                return Task.CompletedTask;
            });
        var unitOfWork = TransactionFor<List<ObligationCalculationModel>>(session);
        var logger = new CapturingLogger<ObligationCalculationService>();
        var service = SubmissionYearService(
            ClientReturning(
            [
                ..Quarters(schemeOrgId, 2025, "1250.000"),
                ..Quarters(schemeOrgId, 2026, "1500.000")
            ]),
            logger,
            repository: repository,
            unitOfWork: unitOfWork);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2025, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        // The second insert throws inside the one callback, so the transaction aborts both years.
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == ObligationCalculationValidationMessages.CurrentCalculationExists);
        Assert.Equal(2, creates);
        await unitOfWork.Received(1).ExecuteAsync(
            Arg.Any<Func<IMongoTransaction, CancellationToken, Task<List<ObligationCalculationModel>>>>(),
            Arg.Any<CancellationToken>());
        Assert.DoesNotContain(logger.Entries, entry => entry.EventId.Id == 4);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheTriggerIsMissing_RejectsIt()
    {
        // Arrange
        var submissions = Substitute.For<IPomSubmissionClient>();
        var service = SubmissionYearService(submissions);

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(ObjectId.GenerateNewId().ToString(), 2026, null),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == ObligationCalculationValidationMessages.TriggerRequired);
        await submissions.DidNotReceive().ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheRequestIsMissing_Throws()
    {
        // Arrange
        var service = SubmissionYearService(Substitute.For<IPomSubmissionClient>());

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() =>
            service.CalculateForSchemeAndSubmissionYearAsync(null!, TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("request", exception.ParamName);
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
        int windowYears = 3) =>
        Service(
            repository ?? Substitute.For<IObligationCalculationRepository>(),
            logger ?? new CapturingLogger<ObligationCalculationService>(),
            unitOfWork ?? TransactionFor<List<ObligationCalculationModel>>(Substitute.For<IClientSessionHandle>()),
            new FixedTime(utcNow ?? s_utc),
            CalculationConfig(windowYears: windowYears),
            submissions: submissions);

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
