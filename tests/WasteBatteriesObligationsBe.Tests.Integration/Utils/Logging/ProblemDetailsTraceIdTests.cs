using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using WasteBatteriesObligationsBe.Tests.Integration.Utils;

namespace WasteBatteriesObligationsBe.Tests.Integration.Utils.Logging;

public partial class ProblemDetailsTraceIdTests
{
    [Fact]
    public async Task Get_WhenTraceHeaderIsAbsent_ReturnsActivityTraceId()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TestApplicationFactory();
        using var client = factory.CreateAuthenticatedClient();

        var traceId = await GetBadRequest(client, cancellationToken);

        Assert.Matches(ActivityTraceIdPattern(), traceId);
    }

    [Fact]
    public async Task Get_WhenTraceHeaderIsPresent_ReturnsHeader()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TestApplicationFactory();
        using var client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("x-cdp-request-id", "trace-mismatch-check-001");

        var traceId = await GetBadRequest(client, cancellationToken);

        Assert.Equal("trace-mismatch-check-001", traceId);
    }

    [Fact]
    public async Task Get_WhenTraceHeaderIsBlank_ReturnsActivityTraceId()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new TestApplicationFactory();
        using var client = factory.CreateAuthenticatedClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("x-cdp-request-id", "   ");

        var traceId = await GetBadRequest(client, cancellationToken);

        Assert.Matches(ActivityTraceIdPattern(), traceId);
    }

    private static async Task<string> GetBadRequest(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(
            "/obligation-calculations?compliancePeriodYear=not-a-number",
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        var traceId = document.RootElement.GetProperty("traceId").GetString();
        Assert.NotNull(traceId);
        return traceId;
    }

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex ActivityTraceIdPattern();

    private sealed class TestApplicationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Jwt:MetadataAddress", "https://idp.test/.well-known/openid-configuration");
            builder.UseSetting("Jwt:Audience", "test-audience");
            // Production does not load the local submissions address.
            builder.UseSetting("SubmitApi:BaseUrl", "https://waste-batteries-submit-backend.test");
            builder.ConfigureTestAuthentication();
        }
    }
}
