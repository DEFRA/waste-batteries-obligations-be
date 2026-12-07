using Swashbuckle.AspNetCore.SwaggerUI;
using System.Diagnostics.CodeAnalysis;
using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.OpenApi;

[ExcludeFromCodeCoverage]
public static class WebApplicationExtensions
{
    // Swagger UI is middleware, not an endpoint, so AllowAnonymous does not apply to it.
    // The fallback policy is Defra ID. This has to run before UseAuthorization, or an
    // anonymous reader of /swagger is challenged.
    public static WebApplication UseSwaggerUi(this WebApplication app)
    {
        if (!SwaggerUiGating.ShouldEnableSwaggerUi(app.Environment, app.Configuration))
        {
            return app;
        }

        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", BearerSecuritySchemeTransformer.DocumentTitle);
            options.RoutePrefix = "swagger";
        });

        return app;
    }

    public static WebApplication MapApiDocumentation(this WebApplication app)
    {
        app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();

        if (SwaggerUiGating.ShouldEnableSwaggerUi(app.Environment, app.Configuration))
        {
            app.MapGet("/", () => Results.Redirect("/swagger"))
                .AllowAnonymous()
                .ExcludeFromDescription();
        }

        return app;
    }
}
