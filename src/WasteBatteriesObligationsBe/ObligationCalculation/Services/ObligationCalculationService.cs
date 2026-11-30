using FluentValidation;
using FluentValidation.Results;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.Utils.Logging;
using WasteBatteriesObligationsBe.Utils.Mongo;
using WasteBatteriesObligationsBe.Utils.Time;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

public interface IObligationCalculationService
{
    Task<ObligationCalculationModel> CreateAsync(
        ObligationCalculationBase calculation,
        CancellationToken cancellationToken = default);

    Task<ObligationCalculationModel> AddVersionAsync(
        ObligationCalculationBase calculation,
        CancellationToken cancellationToken = default);

    // Builds the obligation from the submissions and stores it.
    // The first calculation for the scheme and year is version 1. A later call stores the next version.
    Task<ObligationCalculationModel> CalculateAsync(
        CalculationData calculation,
        CancellationToken cancellationToken = default);

    // Reads the current submissions and stores a calculation for each compliance year the submission
    // year affects, up to the current year. Those calculations are one transaction, so a failure
    // stores none of them. Event processing adds its own writes on that same transaction.
    // The first version for a year is 1. A later submission for a year that already has a calculation
    // stores the next version. The trigger is the caller's: manual from the calculate route, event
    // when submission events are processed.
    Task<IReadOnlyList<ObligationCalculationModel>> CalculateForSchemeAndSubmissionYearAsync(
        SchemeSubmissionYear request,
        CancellationToken cancellationToken = default);
}

// Creates and new versions are in the Save partial.
// The calculation from POM submissions is in the Calculate partial.
// These helpers are shared by the writes.
public partial class ObligationCalculationService(
    ObligationCalculationDependencies dependencies,
    ITimeProvider timeProvider,
    ILogger<ObligationCalculationService> logger) : IObligationCalculationService
{
    private static ValidationFailure CalculationFailure(string message) =>
        new("ObligationCalculation", message);

    // Validation and a duplicate key are the caller's response. Any other failure is rethrown and logged.
    private async Task<T> ExecuteSaveAsync<T>(
        Func<IMongoTransaction, CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        try
        {
            return await dependencies.UnitOfWork.ExecuteAsync(work, cancellationToken);
        }
        catch (Exception exception) when (exception is not ValidationException and not DuplicateKeyOnSaveException)
        {
            logger.FailedToSaveObligationCalculation(exception);
            throw;
        }
    }
}
