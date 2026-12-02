using FluentValidation;
using FluentValidation.Results;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.Utils.Logging;
using WasteBatteriesObligationsBe.Utils.Mongo;
using WasteBatteriesObligationsBe.Utils.Time;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

public interface IObligationCalculationService
{
    // Reads the current submissions and stores a calculation for each compliance year the submission
    // year affects, up to the current year. A year with no submissions of its own is left out.
    // On 1 January that current year is in range and has nothing filed yet. Those calculations are
    // one transaction, so a failure stores none of them. Event processing adds its own writes on that
    // same transaction.
    // The first version for a year is 1. A later submission for a year that already has a calculation
    // stores the next version. The trigger is the caller's: manual from the calculate route, event
    // when submission events are processed.
    Task<IReadOnlyList<ObligationCalculationModel>> CalculateForSchemeAndSubmissionYearAsync(
        SchemeSubmissionYear request,
        CancellationToken cancellationToken = default);

    // Every stored version for the compliance year. Scheme narrows that to one scheme.
    // A year with nothing stored is an empty list.
    Task<IReadOnlyList<ObligationCalculationModel>> GetAsync(
        ObligationCalculationFilterRequest request,
        CancellationToken cancellationToken = default);
}

// The calculation from POM submissions is in the Calculate partial.
// The save partial turns that calculation into the first version or the next one.
// The query partial reads the stored versions.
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
