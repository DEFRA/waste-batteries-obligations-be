using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using WasteBatteriesObligationsBe.ObligationCalculation.Endpoints;
using WasteBatteriesObligationsBe.ObligationCalculation.Validators;
using WasteBatteriesObligationsBe.SubmitApi;
using WasteBatteriesObligationsBe.Tests.Integration.Utils;

namespace WasteBatteriesObligationsBe.Tests.Integration.ObligationCalculation;

public partial class ObligationCalculationEndpointsTests
{
    private const string ListSchemeOrgId = "674a1b2c3d4e5f6789012481";

    private const string OtherListSchemeOrgId = "674a1b2c3d4e5f6789012482";

    private const string MissingListSchemeOrgId = "674a1b2c3d4e5f6789012499";

    private const int ListYear = 2011;

    [Fact]
    public async Task List_WhenCredentialsAreMissing_ReturnsUnauthorized()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateAnonymousClient();

        // Act
        var response = await client.GetAsync(CalculationsUrl(ListYear), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task List_WhenTheYearIsMissing_ReturnsBadRequest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateClient();

        // Act
        var response = await client.GetAsync(ObligationCalculationEndpoints.RoutePrefix, cancellationToken);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Contains(
            CalculationDataValidationMessages.CompliancePeriodYearRequired,
            problem.Errors["compliancePeriodYear"]);
    }

    [Fact]
    public async Task List_WhenTheYearOrSchemeIsInvalid_ReturnsEveryValidationError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateClient();

        // Act
        var response = await client.GetAsync(
            $"{ObligationCalculationEndpoints.RoutePrefix}?schemeOrgId=not-an-id&compliancePeriodYear=12",
            cancellationToken);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Contains(
            ObligationCalculationValidationMessages.SchemeOrgIdObjectId,
            problem.Errors["schemeOrgId"]);
        Assert.Contains(
            CalculationDataValidationMessages.CompliancePeriodYearRange,
            problem.Errors["compliancePeriodYear"]);
    }

    [Fact]
    public async Task List_WhenTheSchemeAndYearHaveNoCalculation_ReturnsAnEmptyList()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateClient();

        // Act
        var missingScheme = await client.GetAsync(
            CalculationsUrl(ListYear, MissingListSchemeOrgId),
            cancellationToken);
        var missingYear = await client.GetAsync(CalculationsUrl(2099), cancellationToken);
        var missingSchemeJson = await missingScheme.Content.ReadAsStringAsync(cancellationToken);
        var missingYearJson = await missingYear.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, missingScheme.StatusCode);
        Assert.Equal(HttpStatusCode.OK, missingYear.StatusCode);
        Assert.Equal("[]", missingSchemeJson);
        Assert.Equal(missingSchemeJson, missingYearJson);
        Snapshot.Match(Readable(JsonNode.Parse(missingSchemeJson)!));
    }

    [Fact]
    public async Task List_WhenTheYearIsSet_ReturnsCurrentAndHistoricalCalculations()
    {
        // Arrange
        // 2011 is unused by the calculate tests, so a year-wide read stays inside this test.
        // Scheme A is calculated twice, so version 1 is historical. Scheme B is calculated once.
        // Scheme B also has 2010, which this year must leave out.
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateClient();
        ReturnListed(
        [
            ..ListedYear(ListSchemeOrgId, ListYear, "1000.000", "01"),
            ..ListedYear(OtherListSchemeOrgId, ListYear, "500.000", "02")
        ]);
        await PostCalculation(client, ListSchemeOrgId, ListYear, cancellationToken);
        await PostCalculation(client, OtherListSchemeOrgId, ListYear, cancellationToken);
        ReturnListed(ListedYear(ListSchemeOrgId, ListYear, "2000.000", "01"));
        await PostCalculation(client, ListSchemeOrgId, ListYear, cancellationToken);
        ReturnListed(ListedYear(OtherListSchemeOrgId, 2010, "250.000", "03"));
        await PostCalculation(client, OtherListSchemeOrgId, 2010, cancellationToken);

        // Act
        var year = await client.GetAsync(CalculationsUrl(ListYear), cancellationToken);
        var scheme = await client.GetAsync(CalculationsUrl(ListYear, ListSchemeOrgId), cancellationToken);
        var sameScheme = await client.GetAsync(
            CalculationsUrl(ListYear, ListSchemeOrgId.ToUpperInvariant()),
            cancellationToken);
        var blankScheme = await client.GetAsync(
            $"{CalculationsUrl(ListYear)}&schemeOrgId=%20%20",
            cancellationToken);
        var yearJson = await year.Content.ReadAsStringAsync(cancellationToken);
        var schemeJson = await scheme.Content.ReadAsStringAsync(cancellationToken);
        var sameSchemeJson = await sameScheme.Content.ReadAsStringAsync(cancellationToken);
        var blankSchemeJson = await blankScheme.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, year.StatusCode);
        Assert.Equal(HttpStatusCode.OK, scheme.StatusCode);
        Assert.Equal(schemeJson, sameSchemeJson);
        Assert.Equal(yearJson, blankSchemeJson);
        var yearCalculations = JsonNode.Parse(yearJson)!.AsArray();
        var schemeCalculations = JsonNode.Parse(schemeJson)!.AsArray();
        Assert.Equal(3, yearCalculations.Count);
        Assert.Equal(2, schemeCalculations.Count);
        Assert.All(
            yearCalculations,
            calculation => Assert.Equal(ListYear, calculation!["compliancePeriodYear"]!.GetValue<int>()));
        Assert.Contains(yearCalculations, calculation => calculation!["isCurrent"]!.GetValue<bool>());
        Assert.Contains(yearCalculations, calculation => !calculation!["isCurrent"]!.GetValue<bool>());
        Assert.Equal(
            [ListSchemeOrgId, ListSchemeOrgId, OtherListSchemeOrgId],
            yearCalculations.Select(calculation => calculation!["schemeOrgId"]!.GetValue<string>()).ToArray());
        Assert.Equal([2, 1], schemeCalculations.Select(calculation => calculation!["version"]!.GetValue<int>()).ToArray());
        Assert.All(
            schemeCalculations,
            calculation => Assert.Equal(ListSchemeOrgId, calculation!["schemeOrgId"]!.GetValue<string>()));
        Snapshot.Match(PinCalculations(yearJson), "year");
        Snapshot.Match(PinCalculations(schemeJson), "scheme");
    }

    private void ReturnListed(IReadOnlyList<PomSubmissionDocument> documents)
    {
        fixture.Submissions.ListAsync(Arg.Any<PomSubmissionQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var query = call.Arg<PomSubmissionQuery>();
                var years = query.CompliancePeriodYears ?? [];
                var items = documents
                    .Where(document => document.SchemeOrgId == query.SchemeOrgId
                        && years.Contains(document.CompliancePeriodYear))
                    .ToList();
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

    private static async Task PostCalculation(
        HttpClient client,
        string schemeOrgId,
        int year,
        CancellationToken cancellationToken)
    {
        var response = await client.PostAsync(AmendedPath(schemeOrgId, year), null, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static List<PomSubmissionDocument> ListedYear(string schemeOrgId, int year, string tonnesEach, string series) =>
        PomSubmissionDocument.Quarters.Select((quarter, index) => new PomSubmissionDocument
        {
            Id = $"674a1b2c3d4e5f6789{series}{year % 100:D2}{index + 1:D2}",
            SchemeOrgId = schemeOrgId,
            CompliancePeriodYear = year,
            CompliancePeriodQuarter = quarter,
            TonnageEntries = [new PomSubmissionTonnage { Tonnes = tonnesEach }]
        }).ToList();

    private static string CalculationsUrl(int year, string? schemeOrgId = null)
    {
        var url = $"{ObligationCalculationEndpoints.RoutePrefix}?compliancePeriodYear={year}";
        return schemeOrgId is null ? url : $"{url}&schemeOrgId={schemeOrgId}";
    }

    // Generated calculation ids change every run. Pins keep a response snapshot stable.
    // schemeOrgId stays as returned: it is the id the caller sent.
    private static string PinCalculations(string json)
    {
        var root = JsonNode.Parse(json) ?? throw new InvalidOperationException("Response JSON was empty.");
        var calculations = new List<JsonObject>();
        CollectCalculations(root, calculations);
        var pins = calculations
            .OrderBy(calculation => calculation["schemeOrgId"]!.GetValue<string>(), StringComparer.Ordinal)
            .ThenBy(calculation => calculation["compliancePeriodYear"]!.GetValue<int>())
            .ThenBy(calculation => calculation["version"]!.GetValue<int>())
            .Select((calculation, index) => (Id: calculation["id"]!.GetValue<string>(), Pin: (index + 1).ToString("x24")))
            .ToDictionary(calculation => calculation.Id, calculation => calculation.Pin, StringComparer.Ordinal);
        ReplaceCalculationIds(root, pins);
        return Readable(root);
    }

    private static void CollectCalculations(JsonNode? node, List<JsonObject> calculations)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    CollectCalculations(item, calculations);
                }

                break;
            case JsonObject calculation when calculation["id"] is not null && calculation["version"] is not null:
                calculations.Add(calculation);
                break;
        }
    }

    private static void ReplaceCalculationIds(JsonNode? node, IReadOnlyDictionary<string, string> pins)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    ReplaceCalculationIds(item, pins);
                }

                break;
            case JsonObject calculation:
                ReplaceId(calculation, "id", pins);
                ReplaceId(calculation, "supersedesCalculationId", pins);
                break;
        }
    }

    private static void ReplaceId(JsonObject calculation, string name, IReadOnlyDictionary<string, string> pins)
    {
        if (calculation[name]?.GetValue<string>() is string id && pins.TryGetValue(id, out var pin))
        {
            calculation[name] = pin;
        }
    }
}
