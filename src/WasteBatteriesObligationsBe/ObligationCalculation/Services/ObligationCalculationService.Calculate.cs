using System.Globalization;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Utils.Logging;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Services;

// One obligation version from the current POM submissions for a scheme.
// The target, configured window and denominator are copied from config onto that version.
// windowYearsForCalc is how many of those years have a submission, which is the denominator.
public partial class ObligationCalculationService
{
    // Stored tonnes are rounded to 3 decimal places, rounded up if midpoint (e.g. 1.2345 then it is rounded to 1.235).
    // The obligation uses the unrounded annualised figures, then that same rounding.
    private const MidpointRounding TonnesRounding = MidpointRounding.AwayFromZero;

    private const int TonnesScale = 3;

    // annualisedTonnes for the compliance year is tonnes × 4 ÷ quarters, or zero when the year is missing.
    // Earlier years keep their tonnes, however many quarters they have.
    // The obligation is that average, across the years that have a submission, multiplied by the target percentage (e.g. 45%) from config.
    // A compliance year with no submissions of its own is not calculated. Earlier years in the window
    // can still have data: e.g. on 01/01/2027 if there is unlikely to be any submissions for 2027, so if a 2026
    // submission is changed we would recalculate the 2026 obligation but not the 2027 one,
    // A zero return is a submission, so that year is still calculated.
    private ObligationCalculationBase? ToCalculation(CalculationData data)
    {
        var config = dependencies.Config.Value;
        var complianceYear = data.CompliancePeriodYear;
        var placed = new List<PlacedOnMarketYear>(config.WindowYears);
        decimal unroundedAnnualisedTotal = 0;
        var yearsWithData = 0;

        for (var offset = config.WindowYears - 1; offset >= 0; offset--)
        {
            var year = complianceYear - offset;
            var submissions = data.Submissions
                .Where(submission => submission.CompliancePeriodYear == year)
                .ToList();
            var (entry, unroundedAnnualised, hasData) = PlaceYear(year, complianceYear, submissions);
            placed.Add(entry);
            if (hasData)
            {
                yearsWithData++;
                unroundedAnnualisedTotal += unroundedAnnualised;
            }
        }

        if (yearsWithData == 0)
        {
            throw new InvalidOperationException("A calculation needs a year with a submission.");
        }

        // The compliance year is the last entry and this must have submissions for the calc to take place.
        // If there are no quarters it means nothing was filed for that year, so we don't calculate.
        if (placed[^1].QuartersOfData == 0)
        {
            logger.ObligationCalculationYearWithoutSubmissions(data.Submissions[0].SchemeOrgId, complianceYear);
            return null;
        }

        var target = decimal.Parse(config.TargetPercentage, NumberStyles.Number, CultureInfo.InvariantCulture);
        var obligation = unroundedAnnualisedTotal / yearsWithData * target / 100m;

        return new ObligationCalculationBase
        {
            SchemeOrgId = data.Submissions[0].SchemeOrgId,
            // TEMPORARY: Manage Account will supply the scheme name. Until that call exists, the snapshot is blank.
            SchemeName = string.Empty,
            CompliancePeriodYear = complianceYear,
            ObligationTonnes = FormatTonnes(obligation),
            PlacedOnMarketByYear = placed,
            Parameters = new ObligationParameters
            {
                Target = new ObligationTarget
                {
                    Type = ObligationTarget.Percentage,
                    Value = config.TargetPercentage
                },
                WindowYearsInConfig = config.WindowYears,
                WindowYearsForCalc = yearsWithData,
                DenominatorRule = config.DenominatorRule
            },
            Trigger = data.Trigger
        };
    }

    private static (PlacedOnMarketYear Entry, decimal UnroundedAnnualised, bool HasData) PlaceYear(
        int year,
        int complianceYear,
        List<PomSubmissionDocument> submissions)
    {
        if (submissions.Count == 0)
        {
            return (new PlacedOnMarketYear
            {
                Year = year,
                Tonnes = "0.000",
                QuartersOfData = 0,
                AnnualisedTonnes = "0.000"
            }, 0m, false);
        }

        decimal tonnes = 0;
        foreach (var submission in submissions)
        {
            foreach (var entry in submission.TonnageEntries)
            {
                tonnes += decimal.Parse(entry.Tonnes, NumberStyles.Number, CultureInfo.InvariantCulture);
            }
        }

        // Two members filing the same quarter are still one quarter of data.
        var quarters = submissions
            .Select(submission => submission.CompliancePeriodQuarter)
            .Distinct(StringComparer.Ordinal)
            .Count();
        var unroundedAnnualised = year == complianceYear
            ? tonnes * 4m / quarters
            : tonnes;
        var storedTonnes = FormatTonnes(tonnes);
        var storedAnnualised = FormatTonnes(unroundedAnnualised);

        return (new PlacedOnMarketYear
        {
            Year = year,
            Tonnes = storedTonnes,
            QuartersOfData = quarters,
            AnnualisedTonnes = storedAnnualised,
            // The compliance year is an estimate whenever it has fewer than 4 quarters.
            // Comparing the stored figures misses a zero return: 0 × 4 ÷ 3 is still 0.
            IsAnnualisedEstimate = year == complianceYear && quarters != 4,
            SourceSubmissionIds = submissions.ConvertAll(submission => submission.Id)
        }, unroundedAnnualised, true);
    }

    private static string FormatTonnes(decimal value) =>
        decimal.Round(value, TonnesScale, TonnesRounding).ToString("0.000", CultureInfo.InvariantCulture);
}
