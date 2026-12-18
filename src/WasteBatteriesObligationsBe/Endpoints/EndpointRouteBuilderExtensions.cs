using System.Diagnostics.CodeAnalysis;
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

        return app;
    }
}
