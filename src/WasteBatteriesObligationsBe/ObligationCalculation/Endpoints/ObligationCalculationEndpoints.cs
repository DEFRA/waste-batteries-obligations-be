using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using System.Security.Claims;
using WasteBatteriesObligationsBe.Authentication;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;

namespace WasteBatteriesObligationsBe.ObligationCalculation.Endpoints;

public static class ObligationCalculationEndpoints
{
    public const string RoutePrefix = "/obligation-calculations";

    public static RouteGroupBuilder MapObligationCalculationEndpoints(this IEndpointRouteBuilder app) =>
        app.MapObligationCalculationEndpoints(CdpEnvironment.IsProduction(CdpEnvironment.Read()));

    // The read is registered in every environment. The calculate route is a test route.
    // CDP sets ASPNETCORE_ENVIRONMENT to Production in every environment, so that name
    // cannot tell production from dev. The platform name is the ENVIRONMENT variable,
    // and production is "prod".
    internal static RouteGroupBuilder MapObligationCalculationEndpoints(this IEndpointRouteBuilder app, bool isCdpProduction)
    {
        var group = app.MapGroup(RoutePrefix)
            .WithTags("Obligation calculations");

        // Defra ID, or an Entra access token with the admin app role and Obligations.Read.
        // This is the opt-in. A route that does not name AuthPolicies.Entra is Defra ID only.
        group.MapGet(string.Empty, GetList)
            .RequireAuthorization(AuthPolicies.Entra)
            .WithName("GetObligationCalculations")
            .WithSummary("List obligation calculations")
            .Produces<IReadOnlyList<ObligationCalculationModel>>()
            .ProducesValidationProblem();

        if (isCdpProduction)
        {
            return group;
        }

        // TEST ONLY - Not registered in production. The default policy is Defra ID.
        group.MapPost(string.Empty, Calculate)
            .RequireAuthorization()
            .WithName("CalculateObligations")
            .WithSummary("Calculate the obligations affected by a scheme and submission year")
            .Produces<IReadOnlyList<ObligationCalculationModel>>()
            .ProducesValidationProblem();

        return group;
    }

    // Every stored version for the compliance year, current and historical.
    // Scheme narrows that year to one scheme. Nothing stored is an empty list.
    private static async Task<Ok<IReadOnlyList<ObligationCalculationModel>>> GetList(
        [AsParameters] ObligationCalculationFilterRequest request,
        [FromServices] IObligationCalculationService obligationCalculationService,
        CancellationToken cancellationToken)
    {
        var calculations = await obligationCalculationService.GetAsync(request, cancellationToken);
        return TypedResults.Ok(calculations);
    }

    // The year is the submission year, the first time or a later change. This route passes a manual
    // trigger. Event processing calls the same service method with an event trigger.
    private static async Task<Ok<IReadOnlyList<ObligationCalculationModel>>> Calculate(
        [AsParameters] ObligationCalculationKey key,
        ClaimsPrincipal user,
        [FromServices] IObligationCalculationService obligationCalculationService,
        CancellationToken cancellationToken)
    {
        var calculations = await obligationCalculationService.CalculateForSchemeAndSubmissionYearAsync(
            new SchemeSubmissionYear
            {
                SchemeOrgId = key.SchemeOrgId,
                CompliancePeriodYear = key.CompliancePeriodYear,
                Trigger = SubmissionTrigger(user, key.SchemeOrgId, key.CompliancePeriodYear)
            },
            cancellationToken);
        return TypedResults.Ok(calculations);
    }

    // The actor is the caller. The reason names the scheme and the submission year, for a first
    // calculation or a later one. The scheme id is trimmed so spaces around it do not widen the
    // gaps in the reason. Jwt:UserIdClaim is the name claim, so Identity.Name is that id.
    internal static ObligationTrigger SubmissionTrigger(ClaimsPrincipal user, string schemeOrgId, int year) => new()
    {
        Type = ObligationTrigger.Manual,
        Actor = user.Identity?.Name ?? user.FindFirstValue("sub"),
        Reason = $"POM submission for scheme {schemeOrgId.Trim()} in {year.ToString(CultureInfo.InvariantCulture)}"
    };
}

// Scheme and submission year for a calculation. Both are required. The year is the submission's compliance year.
public sealed record ObligationCalculationKey
{
    [FromQuery(Name = "schemeOrgId")]
    public required string SchemeOrgId { get; init; }

    [FromQuery(Name = "compliancePeriodYear")]
    public required int CompliancePeriodYear { get; init; }
}
