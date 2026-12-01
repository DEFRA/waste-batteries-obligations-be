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
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenOneYearIsNewAndAnotherAlreadyExists_StoresBothInOneTransaction()
    {
        // Arrange
        // 2025 has no calculation. 2026 is already at version 4. One transaction inserts both.
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var repository = Substitute.For<IObligationCalculationRepository>();
        var session = Substitute.For<IClientSessionHandle>();
        var current = Stored(Content() with { SchemeOrgId = schemeOrgId }, 4);
        repository
            .FindCurrentAsync(schemeOrgId, 2026, Arg.Any<CancellationToken>())
            .Returns(current);
        repository
            .SupersedeCurrentAsync(session, current.Id, s_utc, Arg.Any<CancellationToken>())
            .Returns(true);
        var unitOfWork = TransactionFor<List<ObligationCalculationModel>>(session);
        var service = SubmissionYearService(
            ClientReturning(
            [
                ..Quarters(schemeOrgId, 2025, "1250.000"),
                ..Quarters(schemeOrgId, 2026, "1500.000")
            ]),
            repository: repository,
            unitOfWork: unitOfWork);

        // Act
        var calculations = await service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2025, ManualTrigger(2025)),
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([2025, 2026], calculations.Select(calculation => calculation.CompliancePeriodYear).ToArray());
        Assert.Equal(1, calculations[0].Version);
        Assert.Null(calculations[0].SupersedesCalculationId);
        Assert.Equal(5, calculations[1].Version);
        Assert.Equal(current.Id, calculations[1].SupersedesCalculationId);
        await repository.Received(1).SupersedeCurrentAsync(session, current.Id, s_utc, Arg.Any<CancellationToken>());
        await repository.Received(2).CreateAsync(session, Arg.Any<ObligationCalculationModel>(), Arg.Any<CancellationToken>());
        await unitOfWork.Received(1).ExecuteAsync(
            Arg.Any<Func<IMongoTransaction, CancellationToken, Task<List<ObligationCalculationModel>>>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheCurrentVersionWasAlreadyReplaced_DoesNotInsert()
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
            .SupersedeCurrentAsync(Arg.Any<IClientSessionHandle>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(false);
        var logger = new CapturingLogger<ObligationCalculationService>();
        var service = SubmissionYearService(
            ClientReturning(Quarters(schemeOrgId, 2026, "1500.000")),
            logger,
            repository,
            TransactionFor<List<ObligationCalculationModel>>(session));

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == ObligationCalculationValidationMessages.CurrentCalculationChanged);
        await repository.DidNotReceive().CreateAsync(
            Arg.Any<IClientSessionHandle>(),
            Arg.Any<ObligationCalculationModel>(),
            Arg.Any<CancellationToken>());
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task CalculateForSchemeAndSubmissionYearAsync_WhenTheNextVersionConflicts_RejectsTheSave()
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
        repository
            .CreateAsync(session, Arg.Any<ObligationCalculationModel>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DuplicateKeyOnSaveException(new Exception("duplicate")));
        var service = SubmissionYearService(
            ClientReturning(Quarters(schemeOrgId, 2026, "1500.000")),
            repository: repository,
            unitOfWork: TransactionFor<List<ObligationCalculationModel>>(session));

        // Act
        Task<IReadOnlyList<ObligationCalculationModel>> Act() => service.CalculateForSchemeAndSubmissionYearAsync(
            Request(schemeOrgId, 2026, ManualTrigger()),
            TestContext.Current.CancellationToken);

        // Assert
        var exception = await Assert.ThrowsAsync<ValidationException>(Act);
        Assert.Contains(
            exception.Errors,
            error => error.ErrorMessage == ObligationCalculationValidationMessages.CurrentCalculationChanged);
    }
}
