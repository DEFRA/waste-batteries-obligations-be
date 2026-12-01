using FluentValidation;
using FluentValidation.Results;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Utils.Logging;
using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

// A submission for one year, the first or a later one, can change every compliance year whose
// window includes it. The current year is the latest year considered. A compliance year with no
// submissions of its own is not calculated. On 1 January that year is in range and has nothing
// filed yet. WindowYears is how many submission years each calculation reads, including the years
// before this one.
public partial class ObligationCalculationService
{
    public async Task<IReadOnlyList<ObligationCalculationModel>> CalculateForSchemeAndSubmissionYearAsync(
        SchemeSubmissionYear request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = request.Trimmed();
        var requestResult = await dependencies.Validators.SchemeSubmissionYear.ValidateAsync(request, cancellationToken);
        if (!requestResult.IsValid)
        {
            // Event processing calls this with the event payload and cannot correct it.
            logger.ObligationCalculationInputInvalid(ValidationErrors(requestResult.Errors));
            throw new ValidationException(requestResult.Errors);
        }

        var scheme = request.SchemeOrgId!;
        var submissionYear = request.CompliancePeriodYear!.Value;
        var windowYears = dependencies.Config.Value.WindowYears;
        var currentYear = timeProvider.UtcNow.Year;
        //Examples:
        //submissionYear = 2023, currentYear = 2027 and windowYears = 3 then -> 2025
        //submissionYear = 2024, currentYear = 2027 and windowYears = 3 then -> 2026
        //submissionYear = 2025, currentYear = 2027 and windowYears = 3 then -> 2027
        //submissionYear = 2026, currentYear = 2027 and windowYears = 3 then -> 2027
        //submissionYear = 2027, currentYear = 2027 and windowYears = 3 then -> 2027
        var latestCalculationYear = (int)Math.Min(currentYear, (long)submissionYear + windowYears - 1);
        //Examples:
        //submissionYear = 2023 and windowYears = 3 then -> 2021
        //submissionYear = 2024 and windowYears = 3 then -> 2022
        //submissionYear = 2025 and windowYears = 3 then -> 2023
        //submissionYear = 2026 and windowYears = 3 then -> 2024
        //submissionYear = 2027 and windowYears = 3 then -> 2025
        var earliestSubmissionYear = (int)((long)submissionYear - windowYears + 1);


        var submissions = await GetCurrentSubmissionsAsync(
            scheme,
            InclusiveYears(earliestSubmissionYear, latestCalculationYear),
            cancellationToken);

        //Saftey check, submissions service should only return submissions for requested years
        RejectFutureSubmissions(submissions, currentYear);

        //Saftey check, submissions service should only return scheme submissions
        var submissionsForCalcs = submissions
            .Where(document => document is not null)
            .Select(document => document.Trimmed())
            .Where(submission => submission.SchemeOrgId == scheme)
            .ToList();

        var pending = new List<CalculationData>();
        var skipped = new List<int>();
        foreach (var year in InclusiveYears(submissionYear, latestCalculationYear))
        {
            var window = InWindow(submissionsForCalcs, year, windowYears);
            if (window.Count == 0)
            {
                skipped.Add(year);
                continue;
            }

            pending.Add(new CalculationData
            {
                CompliancePeriodYear = year,
                Submissions = window,
                Trigger = request.Trigger!
            });
        }

        //Saftey check, should always have submissions coming back
        if (pending.Count == 0)
        {
            throw new ValidationException(
            [
                new ValidationFailure("submissions", CalculationDataValidationMessages.NoCurrentSubmissions)
            ]);
        }

        //Safety check - would not expect any of the data to be invalid since coming from submissions API
        foreach (var data in pending)
        {
            var result = await dependencies.Validators.CalculationData.ValidateAsync(data, cancellationToken);
            if (!result.IsValid)
            {
                // A later year is not stored, and neither is an earlier year from this run.
                logger.ObligationCalculationInputInvalid(ValidationErrors(result.Errors));
                throw new ValidationException(result.Errors);
            }
        }

        //Safety check, thre should always be at least some submissions for the request.CompliancePeriodYear
        foreach (var year in skipped)
        {
            logger.ObligationCalculationSkipped(scheme, year);
        }

        // Ids and timestamps are allocated before the transaction. The callback only writes,
        // and the driver can run it more than once. A failure stores none of the run.
        // Event processing adds its own writes in this callback, on the same transaction.
        // A year with no submissions of its own contributes nothing, so the run can have no writes.
        var writes = await PrepareCalculationWritesAsync(pending, cancellationToken);
        if (writes.Count == 0)
        {
            return [];
        }

        var saved = await ExecuteSaveAsync(
            async (transaction, transactionCancellationToken) =>
            {
                var stored = await WriteCalculationsAsync(writes, transaction, transactionCancellationToken);
                return stored;
            },
            cancellationToken);
        LogStoredCalculations(writes);
        return saved;
    }

    // The current version is read here, outside the transaction, and the row to insert is built
    // with its id and timestamp. The transaction then writes every year or none.
    private async Task<List<PreparedCalculationWrite>> PrepareCalculationWritesAsync(
        List<CalculationData> pending,
        CancellationToken cancellationToken)
    {
        var calculatedAtUtc = timeProvider.UtcNow;
        var writes = new List<PreparedCalculationWrite>(pending.Count);
        foreach (var data in pending)
        {
            var calculation = ToCalculation(data);
            if (calculation is null)
            {
                continue;
            }

            var prepared = await PrepareAsync(calculation, cancellationToken);
            if (prepared.Failures.Count > 0)
            {
                throw new ValidationException(prepared.Failures);
            }

            var current = prepared.Current;
            var stored = current is null
                ? dependencies.Mapper.ToNewCalculation(prepared.Calculation, calculatedAtUtc)
                : dependencies.Mapper.ToNewCalculation(
                    prepared.Calculation,
                    calculatedAtUtc,
                    version: current.Version + 1,
                    supersedesCalculationId: current.Id);
            writes.Add(new PreparedCalculationWrite(current, stored, calculatedAtUtc));
        }

        return writes;
    }

    private async Task<List<ObligationCalculationModel>> WriteCalculationsAsync(
        List<PreparedCalculationWrite> writes,
        IMongoTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var write in writes)
        {
            try
            {
                if (write.Current is null)
                {
                    await dependencies.Repository.CreateAsync(transaction.Session, write.Stored, cancellationToken);
                }
                else
                {
                    await WriteVersionAsync(
                        transaction,
                        write.Current.Id,
                        write.Stored,
                        write.CalculatedAtUtc,
                        cancellationToken);
                }
            }
            catch (DuplicateKeyOnSaveException)
            {
                throw new ValidationException(
                [
                    CalculationFailure(write.Current is null
                        ? ObligationCalculationValidationMessages.CurrentCalculationExists
                        : ObligationCalculationValidationMessages.CurrentCalculationChanged)
                ]);
            }
        }

        return writes.ConvertAll(write => write.Stored);
    }

    private void LogStoredCalculations(List<PreparedCalculationWrite> writes)
    {
        foreach (var write in writes)
        {
            if (write.Current is null)
            {
                logger.StoredObligationCalculation(
                    write.Stored.Id,
                    write.Stored.Version,
                    write.Stored.SchemeOrgId,
                    write.Stored.CompliancePeriodYear);
            }
            else
            {
                logger.StoredObligationCalculationVersion(
                    write.Stored.Id,
                    write.Stored.Version,
                    write.Current.Id,
                    write.Stored.SchemeOrgId,
                    write.Stored.CompliancePeriodYear);
            }
        }
    }

    // A submission dated after this year is not an input. Nothing from this run is stored.
    // This should not happen unless there was an issue/bug getting the submissions
    private void RejectFutureSubmissions(List<PomSubmissionDocument> documents, int currentYear)
    {
        if (!documents.Exists(document => document is not null && document.CompliancePeriodYear > currentYear))
        {
            return;
        }

        var failure = new ValidationFailure("submissions", CalculationDataValidationMessages.SubmissionYearInTheFuture);
        logger.ObligationCalculationInputInvalid(ValidationErrors([failure]));
        throw new ValidationException([failure]);
    }

    private async Task<List<PomSubmissionDocument>> GetCurrentSubmissionsAsync(
        string schemeOrgId,
        int[] years,
        CancellationToken cancellationToken)
    {
        var documents = new List<PomSubmissionDocument>();
        var pageNumber = 1;
        while (true)
        {
            var page = await dependencies.Submissions.ListAsync(
                new PomSubmissionQuery
                {
                    SchemeOrgId = schemeOrgId,
                    CompliancePeriodYears = years,
                    ReturnCurrentOnly = true,
                    PageNumber = pageNumber
                },
                cancellationToken);

            // Page size is left unset so the submissions API applies its own maximum.
            // A page past the end comes back as the last page, with an earlier page number.
            if (page.PageNumber > 0 && page.PageNumber < pageNumber)
            {
                return documents;
            }

            if (page.Items is not { Count: > 0 })
            {
                return documents;
            }

            documents.AddRange(page.Items);
            if (!page.HasNextPage)
            {
                return documents;
            }

            pageNumber++;
        }
    }

    private static List<PomSubmissionDocument> InWindow(
        List<PomSubmissionDocument> submissions,
        int complianceYear,
        int windowYears)
    {
        var oldest = complianceYear - (long)windowYears + 1;
        return submissions.FindAll(submission =>
            submission.CompliancePeriodYear >= oldest && submission.CompliancePeriodYear <= complianceYear);
    }

    private static int[] InclusiveYears(int fromYear, int toYear)
    {
        var years = new int[toYear - fromYear + 1];
        for (var index = 0; index < years.Length; index++)
        {
            years[index] = fromYear + index;
        }

        return years;
    }

    private sealed record PreparedCalculationWrite(
        ObligationCalculationModel? Current,
        ObligationCalculationModel Stored,
        DateTime CalculatedAtUtc);
}
