using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Endpoints;

public static class ObligationCalculationEndpoints
{
    public const string RoutePrefix = "/obligation-calculations";

    public static RouteGroupBuilder MapObligationCalculationEndpoints(this IEndpointRouteBuilder app) =>
        app.MapObligationCalculationEndpoints(CdpEnvironment.IsProduction(CdpEnvironment.Read()));

    // Not registered in production. CDP sets ASPNETCORE_ENVIRONMENT to Production in every
    // environment, so that name cannot tell production from dev. The platform name is the
    // ENVIRONMENT variable, and production is "prod".
    internal static RouteGroupBuilder MapObligationCalculationEndpoints(this IEndpointRouteBuilder app, bool isCdpProduction)
    {
        var group = app.MapGroup(RoutePrefix)
            .WithTags("Obligation calculations");

        if (isCdpProduction)
        {
            return group;
        }

        group.MapPost(string.Empty, Calculate)
            .WithName("CalculateObligations")
            .WithSummary("Calculate the obligations affected by a scheme and submission year")
            .Produces<IReadOnlyList<ObligationCalculationModel>>()
            .ProducesValidationProblem();

        return group;
    }

    // The year is the submission year, the first time or a later change. This route passes a manual
    // trigger. Event processing calls the same service method with an event trigger.
    private static async Task<Ok<IReadOnlyList<ObligationCalculationModel>>> Calculate(
        [AsParameters] ObligationCalculationKey key,
        [FromServices] IObligationCalculationService obligationCalculationService,
        CancellationToken cancellationToken)
    {
        var calculations = await obligationCalculationService.CalculateForSchemeAndSubmissionYearAsync(
            new SchemeSubmissionYear
            {
                SchemeOrgId = key.SchemeOrgId,
                CompliancePeriodYear = key.CompliancePeriodYear,
                Trigger = SubmissionTrigger(key.CompliancePeriodYear)
            },
            cancellationToken);
        return TypedResults.Ok(calculations);
    }

    // The actor marks a calculation started from this route. The reason names the submission year
    // and covers a first calculation and a later one.
    private static ObligationTrigger SubmissionTrigger(int? year) => new()
    {
        Type = ObligationTrigger.Manual,
        Actor = "obligations-service",
        Reason = year is int submissionYear
            ? $"POM submission for {submissionYear.ToString(CultureInfo.InvariantCulture)}"
            : "POM submission"
    };
}

// Scheme and submission year for a calculation. The year is the submission's compliance year.
public sealed record ObligationCalculationKey
{
    [FromQuery(Name = "schemeOrgId")]
    public string? SchemeOrgId { get; init; }

    [FromQuery(Name = "compliancePeriodYear")]
    public int? CompliancePeriodYear { get; init; }
}
