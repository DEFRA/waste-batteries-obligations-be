using System.Diagnostics.CodeAnalysis;
using WasteBatteriesObligationsBe.Example.Endpoints;
using WasteBatteriesObligationsBe.ExampleData.Endpoints;
using WasteBatteriesObligationsBe.ObligationCalculation.Endpoints;

namespace WasteBatteriesObligationsBe.Endpoints;

[ExcludeFromCodeCoverage]
public static class EndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapApiEndpoints(this IEndpointRouteBuilder app)
    {
        // Routes opt into Entra themselves. The fallback policy is Defra ID, so this group
        // must not call RequireAuthorization(): that would combine with the Entra opt-in.
        app.MapObligationCalculationEndpoints();

        // TEMPORARY: Remove before deploying
        app.MapExampleEndpoints().RequireAuthorization();
        app.MapExampleDataEndpoints().RequireAuthorization();

        return app;
    }
}
