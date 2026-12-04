using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using MongoDB.Bson;
using System.Security.Claims;
using WasteBatteriesObligationsBe.ObligationCalculation.Endpoints;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Endpoints;

public class ObligationCalculationEndpointsTests
{
    [Fact]
    public void MapObligationCalculationEndpoints_WhenCdpProduction_MapsTheReadAndLeavesTemporaryRoutesOff()
    {
        // Arrange
        using var app = WebApplication.CreateBuilder().Build();

        // Act
        app.MapObligationCalculationEndpoints(isCdpProduction: true);
        var routes = Routes(app);

        // Assert
        Assert.Equal(["GET /obligation-calculations/"], routes);
    }

    [Fact]
    public void MapObligationCalculationEndpoints_WhenNotCdpProduction_MapsTheReadAndTheTemporaryCalculateRoute()
    {
        // Arrange
        using var app = WebApplication.CreateBuilder().Build();

        // Act
        app.MapObligationCalculationEndpoints(isCdpProduction: false);
        var routes = Routes(app);

        // Assert
        Assert.Equal(
            ["GET /obligation-calculations/", "POST /obligation-calculations/"],
            routes);
    }

    [Fact]
    public void SubmissionTrigger_WhenTheSchemeIdHasSurroundingSpaces_KeepsSingleSpacesInTheReason()
    {
        // Arrange
        var schemeOrgId = ObjectId.GenerateNewId().ToString();
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "user-123")],
            authenticationType: "Test",
            nameType: "sub",
            roleType: ClaimTypes.Role));

        // Act
        var trigger = ObligationCalculationEndpoints.SubmissionTrigger(user, $" {schemeOrgId} ", 2026);

        // Assert
        Assert.Equal(ObligationTrigger.Manual, trigger.Type);
        Assert.Equal($"POM submission for scheme {schemeOrgId} in 2026", trigger.Reason);
        Assert.DoesNotContain("  ", trigger.Reason, StringComparison.Ordinal);
    }

    private static List<string> Routes(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint =>
            {
                var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Single();
                return $"{method} {endpoint.RoutePattern.RawText}";
            })
            .Order(StringComparer.Ordinal)
            .ToList();
}
