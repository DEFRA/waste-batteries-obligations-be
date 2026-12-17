using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using System.Net;
using System.Text.Json;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.Tests.Integration.Utils;

namespace WasteBatteriesObligationsBe.Tests.Integration.Utils.Logging;

public class ExceptionLoggingHandlerTests
{
    [Fact]
    public async Task Get_WhenEndpointThrows_ReturnsProblemDetailsWithoutExceptionMessage()
    {
        const string exceptionMessage = "secret boom";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TestApplicationFactory();
        using var client = factory.CreateAuthenticatedClient();
        factory.Calculations
            .GetAsync(Arg.Any<ObligationCalculationFilterRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(exceptionMessage));

        var response = await client.GetAsync("/obligation-calculations", cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status500InternalServerError, problem.Status);
        Assert.Equal("An error occurred while processing your request.", problem.Title);
        Assert.DoesNotContain(exceptionMessage, body);
    }

    [Fact]
    public async Task Get_WhenQueryDoesNotBindInProduction_ReturnsBadRequestProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TestApplicationFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            // Production has no Jwt section, and Program reads it before test configuration is applied.
            builder.UseSetting("Jwt:MetadataAddress", "https://idp.test/.well-known/openid-configuration");
            builder.UseSetting("Jwt:Audience", "test-audience");
            // Production does not load the local submissions address.
            builder.UseSetting("SubmitApi:BaseUrl", "https://waste-batteries-submit-backend.test");
        });
        using var client = factory.CreateAuthenticatedClient();

        var response = await client.GetAsync(
            "/obligation-calculations?compliancePeriodYear=not-a-number",
            cancellationToken);
        var problem = JsonSerializer.Deserialize<ProblemDetails>(
            await response.Content.ReadAsStringAsync(cancellationToken),
            JsonSerializerOptions.Web);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Equal("Bad request", problem.Title);
        Assert.Contains("not-a-number", problem.Detail);
    }

    private sealed class TestApplicationFactory : WebApplicationFactory<Program>
    {
        public readonly IObligationCalculationService Calculations = Substitute.For<IObligationCalculationService>();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureTestAuthentication();

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IObligationCalculationService>();
                services.AddSingleton(Calculations);
            });
        }
    }
}
