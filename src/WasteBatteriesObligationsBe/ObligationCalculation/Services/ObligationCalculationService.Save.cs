using FluentValidation;
using FluentValidation.Results;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.Utils.Logging;
using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

// A year with no current version is stored as version 1. A year that already has one stores the next
// version, pointing at the one it replaces. The previous document keeps its figure.
// The same transaction clears isCurrent and sets updatedAtUtc.
public partial class ObligationCalculationService
{
    // Trims the calculation, checks its shape, and reads the current version.
    // The id and timestamp are allocated here. The transaction callback only writes, and the driver can run it more than once.
    // A shape failure is logged as an error: the caller is event processing, not a person correcting a form.
    private async Task<PreparedCalculation> PrepareAsync(
        ObligationCalculationBase calculation,
        DateTime calculatedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(calculation);
        calculation = calculation.Trimmed();
        var result = await dependencies.Validators.Calculation.ValidateAsync(calculation, cancellationToken);
        if (!result.IsValid)
        {
            logger.ObligationCalculationInvalid(ValidationErrors(result.Errors));
            throw new ValidationException(result.Errors);
        }

        var current = await dependencies.Repository.FindCurrentAsync(
            calculation.SchemeOrgId,
            calculation.CompliancePeriodYear,
            cancellationToken);
        var stored = current is null
            ? dependencies.Mapper.ToNewCalculation(calculation, calculatedAtUtc)
            : dependencies.Mapper.ToNewCalculation(
                calculation,
                calculatedAtUtc,
                version: current.Version + 1,
                supersedesCalculationId: current.Id);
        return new PreparedCalculation(current, stored);
    }

    private async Task WriteCalculationAsync(
        PreparedCalculation prepared,
        IMongoTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            if (prepared.Current is null)
            {
                await dependencies.Repository.CreateAsync(transaction.Session, prepared.Stored, cancellationToken);
            }
            else
            {
                await WriteVersionAsync(transaction, prepared.Current.Id, prepared.Stored, cancellationToken);
            }
        }
        catch (DuplicateKeyOnSaveException)
        {
            throw new ValidationException(
            [
                CalculationFailure(prepared.Current is null
                    ? ObligationCalculationValidationMessages.CurrentCalculationExists
                    : ObligationCalculationValidationMessages.CurrentCalculationChanged)
            ]);
        }
    }

    private void LogStoredCalculation(PreparedCalculation prepared)
    {
        if (prepared.Current is null)
        {
            logger.StoredObligationCalculation(
                prepared.Stored.Id,
                prepared.Stored.Version,
                prepared.Stored.SchemeOrgId,
                prepared.Stored.CompliancePeriodYear);
        }
        else
        {
            logger.StoredObligationCalculationVersion(
                prepared.Stored.Id,
                prepared.Stored.Version,
                prepared.Current.Id,
                prepared.Stored.SchemeOrgId,
                prepared.Stored.CompliancePeriodYear);
        }
    }

    private static string ValidationErrors(IReadOnlyList<ValidationFailure> failures) =>
        string.Join("; ", failures.Select(failure => $"{failure.PropertyName}: {failure.ErrorMessage}"));

    // The unique index allows one current version for the scheme and year, so the current row is cleared
    // before the next version is inserted. Both writes use the caller's transaction.
    private async Task WriteVersionAsync(
        IMongoTransaction transaction,
        string currentId,
        ObligationCalculationModel calculation,
        CancellationToken cancellationToken)
    {
        var superseded = await dependencies.Repository.SupersedeCurrentAsync(
            transaction.Session,
            currentId,
            calculation.CalculatedAtUtc,
            cancellationToken);

        if (!superseded)
        {
            throw new ValidationException(
            [
                CalculationFailure(ObligationCalculationValidationMessages.CurrentCalculationChanged)
            ]);
        }

        await dependencies.Repository.CreateAsync(transaction.Session, calculation, cancellationToken);
    }

    // The version this save replaces, when there is one, and the document it inserts.
    private sealed record PreparedCalculation(
        ObligationCalculationModel? Current,
        ObligationCalculationModel Stored);
}
