using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using NSubstitute;
using System.Net;
using System.Text.Json;
using WasteBatteriesObligationsBe.ObligationCalculation.Endpoints;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Tests.Integration.Utils;

namespace WasteBatteriesObligationsBe.Tests.Integration.ObligationCalculation;

public partial class ObligationCalculationEndpointsTests
{
    private static readonly int[] s_years2024To2026 = [2024, 2025, 2026];

    private static readonly int[] s_years2022To2026 = [2022, 2023, 2024, 2025, 2026];

    private static readonly int[] s_years2023To2026 = [2023, 2024, 2025, 2026];

    private const string AmendedCurrentSchemeOrgId = "674a1b2c3d4e5f6789012471";

    private const string AmendedEarlierSchemeOrgId = "674a1b2c3d4e5f6789012472";

    private const string MissingYearsSchemeOrgId = "674a1b2c3d4e5f6789012473";

    private const string CurrentYearWithoutSubmissionsSchemeOrgId = "674a1b2c3d4e5f6789012474";

    private const string SecondSubmissionSchemeOrgId = "674a1b2c3d4e5f6789012475";

    private const string PinnedFirstCalculationId = "000000000000000000000001";

    private const string PinnedSecondCalculationId = "000000000000000000000002";

    private const string PinnedThirdCalculationId = "000000000000000000000003";

    [Fact]
    public async Task SubmissionYear_WhenTheYearIsCurrent_StoresOneManualCalculation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ReturnSubmissions(AmendedCurrentSchemeOrgId);
        using var client = fixture.CreateClient();

        // Act
        var response = await client.PostAsync(AmendedPath(AmendedCurrentSchemeOrgId, 2026), null, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var stored = await Stored(AmendedCurrentSchemeOrgId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Snapshot.Match(ResponseJson(json, PinnedFirstCalculationId), "response");
        Snapshot.Match(StoredJson(Assert.Single(stored), PinnedFirstCalculationId), "stored");
        await fixture.Submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.SchemeOrgId == AmendedCurrentSchemeOrgId
                && query.ReturnCurrentOnly == true
                && query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(s_years2024To2026)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SubmissionYear_WhenAnEarlierYearIsSubmitted_StoresEachAffectedYear()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ReturnSubmissions(AmendedEarlierSchemeOrgId);
        using var client = fixture.CreateClient();

        // Act
        var response = await client.PostAsync(AmendedPath(AmendedEarlierSchemeOrgId, 2024), null, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var stored = await Stored(AmendedEarlierSchemeOrgId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Snapshot.Match(
            ResponseJson(json, PinnedFirstCalculationId, PinnedSecondCalculationId, PinnedThirdCalculationId),
            "response");
        Snapshot.Match(
            StoredJson(stored, PinnedFirstCalculationId, PinnedSecondCalculationId, PinnedThirdCalculationId),
            "stored");
        await fixture.Submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(s_years2022To2026)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SubmissionYear_WhenEarlierYearsAreMissing_StoresADifferentDenominatorForEachYear()
    {
        // Arrange
        // Current year is 2026. A 2025 submission is inside 2025 and 2026. 2023 and 2024 were never filed.
        // 2025: 2,000 ÷ 1 × 45% = 900.000, so the configured window is 3 and the calculation uses 1 year.
        // 2026: (2,000 + 8,000) ÷ 2 × 45% = 2,250.000, so the calculation uses 2 years.
        var cancellationToken = TestContext.Current.CancellationToken;
        ReturnSubmissions(
            MissingYearsSchemeOrgId,
            [
                ..AmendedYear(MissingYearsSchemeOrgId, 2025, "500.000"),
                ..AmendedYear(MissingYearsSchemeOrgId, 2026, "2000.000")
            ]);
        using var client = fixture.CreateClient();

        // Act
        var response = await client.PostAsync(AmendedPath(MissingYearsSchemeOrgId, 2025), null, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var stored = await Stored(MissingYearsSchemeOrgId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Snapshot.Match(
            ResponseJson(json, PinnedFirstCalculationId, PinnedSecondCalculationId),
            "response");
        Snapshot.Match(
            StoredJson(stored, PinnedFirstCalculationId, PinnedSecondCalculationId),
            "stored");
        await fixture.Submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.SchemeOrgId == MissingYearsSchemeOrgId
                && query.ReturnCurrentOnly == true
                && query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(s_years2023To2026)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SubmissionYear_WhenTheCurrentYearHasNoSubmissions_StoresTheEarlierYears()
    {
        // Arrange
        // Current year is 2026. A 2024 submission is inside 2024, 2025 and 2026.
        // 2026 has no submissions of its own, so only 2024 and 2025 are stored.
        // 2024: (1,000 + 2,000 + 4,000) ÷ 3 × 45% = 1,050.000
        // 2025: (2,000 + 4,000 + 5,000) ÷ 3 × 45% = 1,650.000
        var cancellationToken = TestContext.Current.CancellationToken;
        var schemeOrgId = CurrentYearWithoutSubmissionsSchemeOrgId;
        ReturnSubmissions(
            schemeOrgId,
            AmendedDocuments(schemeOrgId).Where(document => document.CompliancePeriodYear != 2026).ToList());
        using var client = fixture.CreateClient();

        // Act
        var response = await client.PostAsync(AmendedPath(schemeOrgId, 2024), null, cancellationToken);
        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        var stored = await Stored(schemeOrgId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([2024, 2025], stored.Select(document => document["compliancePeriodYear"].AsInt32).Order().ToArray());
        Snapshot.Match(
            ResponseJson(json, PinnedFirstCalculationId, PinnedSecondCalculationId),
            "response");
        Snapshot.Match(
            StoredJson(stored, PinnedFirstCalculationId, PinnedSecondCalculationId),
            "stored");
        var entry = Assert.Single(fixture.Logger.Entries, logged => logged.EventId.Id == 11);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(
            $"No submissions for scheme {schemeOrgId} compliance year 2026, so no calculation was stored",
            entry.Message);
        await fixture.Submissions.Received(1).ListAsync(
            Arg.Is<PomSubmissionQuery>(query =>
                query.SchemeOrgId == schemeOrgId
                && query.CompliancePeriodYears != null
                && query.CompliancePeriodYears.SequenceEqual(s_years2022To2026)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SubmissionYear_WhenTheYearIsSubmittedAgain_StoresTheNextVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ReturnSubmissions(SecondSubmissionSchemeOrgId);
        using var client = fixture.CreateClient();

        // Act
        var first = await client.PostAsync(AmendedPath(SecondSubmissionSchemeOrgId, 2026), null, cancellationToken);
        var second = await client.PostAsync(AmendedPath(SecondSubmissionSchemeOrgId, 2026), null, cancellationToken);
        var stored = await Stored(SecondSubmissionSchemeOrgId, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, stored.Count);
        Assert.Equal(1, stored[0]["version"].AsInt32);
        Assert.False(stored[0]["isCurrent"].AsBoolean);
        Assert.Equal(BsonType.DateTime, stored[0]["updatedAtUtc"].BsonType);
        Assert.Equal(2, stored[1]["version"].AsInt32);
        Assert.True(stored[1]["isCurrent"].AsBoolean);
        Assert.True(stored[1]["updatedAtUtc"].IsBsonNull);
        Assert.Equal(stored[0]["_id"], stored[1]["supersedesCalculationId"]);
    }

    [Fact]
    public async Task SubmissionYear_WhenTheSchemeOrYearIsMissing_ReturnsBadRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateClient();

        // Act
        var missingBoth = await client.PostAsync(ObligationCalculationEndpoints.RoutePrefix, null, cancellationToken);
        var missingYear = await client.PostAsync(
            $"{ObligationCalculationEndpoints.RoutePrefix}?schemeOrgId={AmendedCurrentSchemeOrgId}",
            null,
            cancellationToken);

        // Assert
        await AssertRequired(missingBoth, "schemeOrgId", cancellationToken);
        await AssertRequired(missingYear, "compliancePeriodYear", cancellationToken);
    }

    [Fact]
    public async Task SubmissionYear_WhenCredentialsAreMissing_ReturnsUnauthorized()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateAnonymousClient();

        // Act
        var response = await client.PostAsync(AmendedPath(AmendedCurrentSchemeOrgId, 2026), null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private void ReturnSubmissions(string schemeOrgId, IReadOnlyList<PomSubmissionDocument>? documents = null)
    {
        documents ??= AmendedDocuments(schemeOrgId);
        fixture.Submissions.ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<PomSubmissionQuery>();
                var years = query.CompliancePeriodYears ?? [];
                var items = documents.Where(document => years.Contains(document.CompliancePeriodYear)).ToList();
                return new PomSubmissionPage
                {
                    Items = items,
                    PageNumber = query.PageNumber ?? 1,
                    PageSize = Math.Max(items.Count, 1),
                    TotalCount = items.Count,
                    HasNextPage = false
                };
            });
    }

    private static List<PomSubmissionDocument> AmendedDocuments(string schemeOrgId) =>
    [
        ..AmendedYear(schemeOrgId, 2022, "250.000"),
        ..AmendedYear(schemeOrgId, 2023, "500.000"),
        ..AmendedYear(schemeOrgId, 2024, "1000.000"),
        ..AmendedYear(schemeOrgId, 2025, "1250.000"),
        ..AmendedYear(schemeOrgId, 2026, "1500.000")
    ];

    // Fixed submission ids, so sourceSubmissionIds in the stored snapshot do not change between runs.
    private static IEnumerable<PomSubmissionDocument> AmendedYear(string schemeOrgId, int year, string tonnesEach) =>
        PomSubmissionDocument.Quarters.Select((quarter, index) => new PomSubmissionDocument
        {
            Id = $"674a1b2c3d4e5f6789{year:D4}{index + 1:D2}",
            SchemeOrgId = schemeOrgId,
            CompliancePeriodYear = year,
            CompliancePeriodQuarter = quarter,
            TonnageEntries = [new PomSubmissionTonnage { Tonnes = tonnesEach }]
        });

    private static string AmendedPath(string schemeOrgId, int year) =>
        $"{ObligationCalculationEndpoints.RoutePrefix}?schemeOrgId={schemeOrgId}&compliancePeriodYear={year}";

    private static async Task AssertRequired(HttpResponseMessage response, string parameter, CancellationToken cancellationToken)
    {
        var problem = JsonSerializer.Deserialize<ProblemDetails>(
            await response.Content.ReadAsStringAsync(cancellationToken),
            JsonSerializerOptions.Web);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal("Bad request", problem.Title);
        Assert.Contains(parameter, problem.Detail, StringComparison.OrdinalIgnoreCase);
    }
}
