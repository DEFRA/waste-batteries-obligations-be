using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using WasteBatteriesObligationsBe.Authentication;
using WasteBatteriesObligationsBe.ObligationCalculation.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Requests;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;

namespace WasteBatteriesObligationsBe.Tests.Integration.Authentication;

// Real JwtBearer pipeline, with signing keys supplied in-process. No metadata call.
public sealed class BearerAuthenticationTests : IDisposable
{
    private const string DefraIssuer = "https://idp.test";
    private const string DefraAudience = "defra-audience";
    private const string EntraIssuer = "https://login.microsoftonline.com/tenant/v2.0";
    private const string EntraClientId = "admin-client";
    private const string GraphAudience = "00000003-0000-0000-c000-000000000000";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test-key" };
    private readonly WebApplicationFactory<Program> _factory;

    public BearerAuthenticationTests()
    {
        var signingKey = _key;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:MetadataAddress"] = $"{DefraIssuer}/.well-known/openid-configuration",
                    ["Jwt:Audience"] = DefraAudience,
                    ["Jwt:RequireHttpsMetadata"] = "true",
                    ["Entra:MetadataAddress"] = $"{EntraIssuer}/.well-known/openid-configuration",
                    ["Entra:Audience"] = EntraClientId,
                    ["Entra:RequiredRole"] = "admin",
                    ["Entra:RequireHttpsMetadata"] = "true",
                    [$"{PomSubmissionEventConsumer.SectionName}:Enabled"] = "false"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IObligationCalculationService, EmptyCalculations>();
        services.PostConfigure<JwtBearerOptions>(AuthSchemes.DefraId, options =>
            UseLocalKeys(options, signingKey, DefraIssuer, DefraAudience));
        services.PostConfigure<JwtBearerOptions>(AuthSchemes.Entra, options =>
            UseLocalKeys(options, signingKey, EntraIssuer));
            });
        });
    }

    [Fact]
    public async Task Post_WithAnEntraAccessToken_IsForbidden()
    {
        var response = await Send(
            HttpMethod.Post,
            "/obligation-calculations?schemeOrgId=scheme-1&compliancePeriodYear=2024",
            Token(EntraIssuer, EntraClientId, role: "admin", scope: "openid Obligations.Read"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_WithADefraIdToken_ReturnsTheCalculations()
    {
        var response = await Send(
            HttpMethod.Post,
            "/obligation-calculations?schemeOrgId=scheme-1&compliancePeriodYear=2024",
            Token(DefraIssuer, DefraAudience));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Get_WithADefraIdToken_ReturnsTheCalculations()
    {
        var response = await Send(Token(DefraIssuer, DefraAudience));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Get_WithAnEntraAccessToken_ReturnsTheCalculations()
    {
        var response = await Send(Token(
            EntraIssuer,
            EntraClientId,
            role: "admin",
            scope: "openid Obligations.Read"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Get_WithAnEntraIdToken_IsForbidden()
    {
        // An ID token has the admin role and no scp.
        var response = await Send(Token(EntraIssuer, EntraClientId, role: "admin"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Get_WithAnEntraTokenForAnotherScope_IsForbidden()
    {
        // Submissions.Write is a scope on the same app registration. It does not allow the list.
        var response = await Send(Token(
            EntraIssuer,
            EntraClientId,
            role: "admin",
            scope: "Submissions.Write"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Get_WithAnExpiredEntraToken_IsRejected()
    {
        var response = await Send(Token(
            EntraIssuer,
            EntraClientId,
            role: "admin",
            expires: DateTime.UtcNow.AddHours(-1)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("invalid_token", WwwAuthenticate(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_WithAGraphEntraToken_IsRejected()
    {
        // user.read. The audience is Microsoft Graph, not this API.
        var response = await Send(Token(EntraIssuer, GraphAudience, role: "admin", scope: "User.Read"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Get_WithAnEntraTokenSignedBySomeoneElse_IsRejected()
    {
        using var other = RSA.Create(2048);
        var response = await Send(Token(
            EntraIssuer,
            EntraClientId,
            role: "admin",
            signingKey: new RsaSecurityKey(other) { KeyId = "other-key" }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Get_WithAnEntraTokenMissingTheAdminRole_IsForbidden()
    {
        var response = await Send(Token(EntraIssuer, EntraClientId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Get_WithAnEntraToken_DoesNotLogADefraIdFailure()
    {
        var logs = new LogCollector();
        using var factory = Factory(logs, _key);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/obligation-calculations?compliancePeriodYear=2024");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            Token(EntraIssuer, EntraClientId, role: "admin", scope: "openid Obligations.Read"));

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = logs.Text();
        Assert.Contains("Successfully validated the token", text);
        Assert.DoesNotContain("Failed to validate the token", text);
        Assert.DoesNotContain("Bearer was not authenticated", text);
    }

    [Fact]
    public async Task Get_WithADefraIdToken_DoesNotLogAnEntraFailure()
    {
        var logs = new LogCollector();
        using var factory = Factory(logs, _key);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/obligation-calculations?compliancePeriodYear=2024");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            Token(DefraIssuer, DefraAudience));

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = logs.Text();
        Assert.Contains("Successfully validated the token", text);
        Assert.DoesNotContain("Failed to validate the token", text);
        Assert.DoesNotContain("Entra was not authenticated", text);
    }

    [Fact]
    public async Task Get_WithAnExpiredEntraToken_LogsOnlyTheEntraFailure()
    {
        var logs = new LogCollector();
        using var factory = Factory(logs, _key);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/obligation-calculations?compliancePeriodYear=2024");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            Token(EntraIssuer, EntraClientId, role: "admin", expires: DateTime.UtcNow.AddHours(-1)));

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var text = logs.Text();
        Assert.Equal(1, Count(text, "Failed to validate the token"));
        Assert.Contains("Entra was not authenticated", text);
        Assert.DoesNotContain("Bearer was not authenticated", text);
    }

    [Fact]
    public async Task Get_WithAnExpiredDefraIdToken_LogsOnlyTheDefraIdFailure()
    {
        var logs = new LogCollector();
        using var factory = Factory(logs, _key);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/obligation-calculations?compliancePeriodYear=2024");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            Token(DefraIssuer, DefraAudience, expires: DateTime.UtcNow.AddHours(-1)));

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var text = logs.Text();
        Assert.Equal(1, Count(text, "Failed to validate the token"));
        Assert.Contains("Bearer was not authenticated", text);
        Assert.DoesNotContain("Entra was not authenticated", text);
    }

    private static int Count(string text, string value) =>
        text.Split(value).Length - 1;

    public void Dispose()
    {
        _factory.Dispose();
        _key.Rsa?.Dispose();
    }

    private Task<HttpResponseMessage> Send(string token) =>
        Send(HttpMethod.Get, "/obligation-calculations?compliancePeriodYear=2024", token);

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, string token)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private string Token(
        string issuer,
        string audience,
        string? role = null,
        string? scope = null,
        DateTime? expires = null,
        RsaSecurityKey? signingKey = null)
    {
        var claims = new List<Claim> { new("oid", "user-1"), new("sub", "user-1") };
        if (role is not null)
        {
            claims.Add(new Claim("roles", role));
        }

        if (scope is not null)
        {
            claims.Add(new Claim("scp", scope));
        }

        var expiry = expires ?? DateTime.UtcNow.AddMinutes(5);
        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            notBefore: expiry.AddMinutes(-10),
            expires: expiry,
            signingCredentials: new SigningCredentials(signingKey ?? _key, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static void UseLocalKeys(JwtBearerOptions options, RsaSecurityKey key, string issuer, string? audience = null)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = issuer };
        configuration.SigningKeys.Add(key);
        options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
        options.TokenValidationParameters.ClockSkew = TimeSpan.Zero;
        options.TokenValidationParameters.ValidIssuer = issuer;
        if (audience is not null)
        {
            options.TokenValidationParameters.ValidAudience = audience;
        }
    }

    private static string WwwAuthenticate(HttpResponseMessage response) =>
        response.Headers.WwwAuthenticate.ToString();

    private static WebApplicationFactory<Program> Factory(LogCollector logs, RsaSecurityKey key) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:MetadataAddress"] = $"{DefraIssuer}/.well-known/openid-configuration",
                    ["Jwt:Audience"] = DefraAudience,
                    ["Jwt:RequireHttpsMetadata"] = "true",
                    ["Entra:MetadataAddress"] = $"{EntraIssuer}/.well-known/openid-configuration",
                    ["Entra:Audience"] = EntraClientId,
                    ["Entra:RequiredRole"] = "admin",
                    ["Entra:RequireHttpsMetadata"] = "true",
                    [$"{PomSubmissionEventConsumer.SectionName}:Enabled"] = "false"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IObligationCalculationService, EmptyCalculations>();
                services.PostConfigure<JwtBearerOptions>(AuthSchemes.DefraId, options =>
                    UseLocalKeys(options, key, DefraIssuer, DefraAudience));
                services.PostConfigure<JwtBearerOptions>(AuthSchemes.Entra, options =>
                    UseLocalKeys(options, key, EntraIssuer));
                services.AddSingleton<ILoggerFactory>(_ =>
                    LoggerFactory.Create(logging =>
                    {
                        logging.AddProvider(logs);
                        logging.SetMinimumLevel(LogLevel.Debug);
                    }));
            });
        });

    private sealed class LogCollector : ILoggerProvider
    {
        private readonly List<string> _messages = [];

        public string Text()
        {
            lock (_messages)
            {
                return string.Join('\n', _messages);
            }
        }

        public ILogger CreateLogger(string categoryName) => new Collector(categoryName, _messages);

        public void Dispose()
        {
        }

        private sealed class Collector(string category, List<string> messages) : ILogger
        {
            public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (messages)
                {
                    messages.Add($"{category}: {formatter(state, exception)}");
                }
            }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }

    private sealed class EmptyCalculations : IObligationCalculationService
    {
        public Task<IReadOnlyList<ObligationCalculationModel>> CalculateForSchemeAndSubmissionYearAsync(
            SchemeSubmissionYear request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ObligationCalculationModel>>([]);

        public Task<IReadOnlyList<ObligationCalculationModel>> GetAsync(
            ObligationCalculationFilterRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ObligationCalculationModel>>([]);
    }
}
