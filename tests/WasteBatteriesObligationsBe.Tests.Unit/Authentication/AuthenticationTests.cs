using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using System.Text.Json;
using WasteBatteriesObligationsBe.Authentication;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.Utils.Http;

namespace WasteBatteriesObligationsBe.Tests.Unit.Authentication;

public class AuthenticationServiceCollectionTests
{
    [Fact]
    public async Task AddAuthenticationAuthorization_AcceptsDefraIdAndEntraWhenEntraIsConfigured()
    {
        using var provider = Provider(
            ("Jwt:MetadataAddress", "https://idp.test/.well-known/openid-configuration"),
            ("Jwt:Audience", "defra-audience"),
            ("Jwt:UserIdClaim", "sub"),
            ("Entra:MetadataAddress", "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration"),
            ("Entra:Audience", "api://admin-client"),
            ("Entra:RequiredRole", "admin"));

        var authentication = provider.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();
        var entra = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(AuthSchemes.Entra);

        Assert.Equal(AuthSchemes.Selector, authentication.DefaultScheme);
        Assert.NotNull(await schemes.GetSchemeAsync(AuthSchemes.Entra));
        Assert.Equal(
            "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration",
            entra.MetadataAddress);
        Assert.False(entra.MapInboundClaims);
        Assert.True(entra.RequireHttpsMetadata);
        Assert.Equal(EntraConfig.UserIdClaim, entra.TokenValidationParameters.NameClaimType);
        Assert.Equal(EntraConfig.RoleClaim, entra.TokenValidationParameters.RoleClaimType);
        Assert.Contains("api://admin-client", entra.TokenValidationParameters.ValidAudiences);
        Assert.Contains("admin-client", entra.TokenValidationParameters.ValidAudiences);
        Assert.IsType<ProxyHttpMessageHandler>(entra.BackchannelHttpHandler);
        foreach (var configure in provider.GetServices<IConfigureOptions<JwtBearerOptions>>())
        {
            configure.Configure(new JwtBearerOptions());
        }
    }

    [Fact]
    public async Task AddAuthenticationAuthorization_LeavesEntraUnregisteredWhenItIsNotConfigured()
    {
        using var provider = Provider(
            ("Jwt:MetadataAddress", "https://idp.test/.well-known/openid-configuration"),
            ("Jwt:Audience", "defra-audience"),
            ("Jwt:UserIdClaim", "sub"));

        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.Null(await schemes.GetSchemeAsync(AuthSchemes.Entra));
        Assert.Null(provider.GetRequiredService<IOptions<EntraConfig>>().Value.ValidationError());
    }

    [Fact]
    public void AddAuthenticationAuthorization_RejectsEntraWithoutAnAudience()
    {
        using var provider = Provider(
            ("Jwt:MetadataAddress", "https://idp.test/.well-known/openid-configuration"),
            ("Jwt:Audience", "defra-audience"),
            ("Jwt:UserIdClaim", "sub"),
            ("Entra:MetadataAddress", "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration"));

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<EntraConfig>>().Value);

        Assert.Contains("Entra:Audience", exception.Message, StringComparison.Ordinal);
    }

    private static ServiceProvider Provider(params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthenticationAuthorization(configuration);
        return services.BuildServiceProvider();
    }
}

public class BearerSchemeSelectorTests
{
    private const string EntraIssuer = "https://login.microsoftonline.com/tenant/v2.0";

    [Fact]
    public void Select_UsesDefraIdWhenEntraIsNotConfigured()
    {
        var header = Bearer(new { iss = EntraIssuer });

        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select(header, entraIssuer: null));
    }

    [Fact]
    public void Select_UsesDefraIdForADefraIdIssuer()
    {
        var header = Bearer(new { iss = "http://localhost:3200/cdp-defra-id-stub" });

        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select(header, EntraIssuer));
    }

    [Fact]
    public void Select_UsesEntraWhenTheIssuerMatches()
    {
        var header = Bearer(new { iss = EntraIssuer + "/" });

        Assert.Equal(AuthSchemes.Entra, BearerSchemeSelector.Select(header, EntraIssuer));
    }

    [Fact]
    public void Select_UsesEntraForTheStubIssuerWithoutATenantClaim()
    {
        const string stubIssuer = "http://localhost:3210/entra";

        Assert.Equal(
            AuthSchemes.Entra,
            BearerSchemeSelector.Select(Bearer(new { iss = stubIssuer, aud = "local-client-id" }), stubIssuer));
    }

    [Fact]
    public void Select_UsesEntraForAMicrosoftV1Issuer()
    {
        var header = Bearer(new { iss = "https://sts.windows.net/tenant/" });

        Assert.Equal(AuthSchemes.Entra, BearerSchemeSelector.Select(header, EntraIssuer));
    }

    [Fact]
    public void Select_UsesDefraIdWhenTheIssuerIsNotAnEntraAddress()
    {
        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select(Bearer(new { aud = "x" }), EntraIssuer));
        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select(Bearer(new { iss = "not a uri" }), EntraIssuer));
    }

    [Fact]
    public void Select_UsesDefraIdWhenTheBearerTokenIsBlank()
    {
        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select("Bearer   ", EntraIssuer));
        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select("Bearer a.b.c", EntraIssuer));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Basic abc")]
    [InlineData("Bearer not-a-jwt")]
    public void Select_UsesDefraIdWhenTheHeaderIsNotAJwt(string? header)
    {
        var context = new DefaultHttpContext();
        if (header is not null)
        {
            context.Request.Headers.Authorization = header;
        }

        Assert.Equal(AuthSchemes.DefraId, BearerSchemeSelector.Select(context.Request, EntraIssuer));
    }

    private static string Bearer(object payload)
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        var body = Base64UrlEncoder.Encode(JsonSerializer.Serialize(payload));
        return $"Bearer {header}.{body}.";
    }
}

public class EntraRoleAuthorizationHandlerTests
{
    [Fact]
    public async Task HandleAsync_AllowsDefraIdWithoutTheAdminRole()
    {
        var context = Context(AuthSchemes.DefraId, []);

        await Handler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_AllowsEntraWhenTheRoleIsPresent()
    {
        var context = Context(AuthSchemes.Entra, [new Claim(EntraConfig.RoleClaim, "admin"), ReadScope()]);

        await Handler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_RejectsAnEntraTokenIdentifiedByItsTenantWhenTheRoleIsMissing()
    {
        var context = Context(
            "AuthenticationTypes.Federation",
            [new Claim("tid", "6f504113-6b64-43f2-ade9-242e05780007")]);

        await Handler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_RejectsEntraWithoutTheRole()
    {
        var context = Context(AuthSchemes.Entra, [new Claim(EntraConfig.RoleClaim, "Admin")]);

        await Handler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_RejectsAnEntraIssuerWithoutTheRole()
    {
        var handler = new EntraRoleAuthorizationHandler(new FixedEntraOptions(new EntraConfig
        {
            MetadataAddress = "http://localhost:3210/entra/.well-known/openid-configuration",
            Audience = "default",
            RequiredRole = "admin"
        }));
        var context = Context(
            "AuthenticationTypes.Federation",
            [new Claim("iss", "http://localhost:3210/entra")]);

        await handler.HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_AllowsAnEntraIssuerWithTheRole()
    {
        var handler = new EntraRoleAuthorizationHandler(new FixedEntraOptions(new EntraConfig
        {
            MetadataAddress = "http://localhost:3210/entra/.well-known/openid-configuration",
            Audience = "default",
            RequiredRole = "admin"
        }));
        var context = Context(
            "AuthenticationTypes.Federation",
            [
                new Claim("iss", "http://localhost:3210/entra"),
                new Claim(EntraConfig.RoleClaim, "admin"),
                ReadScope()
            ]);

        await handler.HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_RejectsAnEntraTokenWithoutTheReadScope()
    {
        var context = Context(AuthSchemes.Entra, [new Claim(EntraConfig.RoleClaim, "admin")]);

        await Handler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_RefusesAnEntraCallerOnTheDefraIdPolicy()
    {
        var context = DefraContext(AuthSchemes.Entra, [new Claim(EntraConfig.RoleClaim, "admin"), ReadScope()]);

        await DefraHandler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_AllowsDefraIdOnTheDefraIdPolicy()
    {
        var context = DefraContext(AuthSchemes.DefraId, []);

        await DefraHandler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    private static EntraRoleAuthorizationHandler Handler() =>
        new(new FixedEntraOptions(new EntraConfig { RequiredRole = "admin" }));

    private static DefraIdAuthorizationHandler DefraHandler() =>
        new(new FixedEntraOptions(new EntraConfig { RequiredRole = "admin" }));

    private static AuthorizationHandlerContext DefraContext(string scheme, IReadOnlyList<Claim> claims)
    {
        var identity = new ClaimsIdentity(claims, scheme, EntraConfig.UserIdClaim, EntraConfig.RoleClaim);
        return new AuthorizationHandlerContext(
            [new DefraIdRequirement()],
            new ClaimsPrincipal(identity),
            resource: null);
    }

    private static Claim ReadScope() => new("scp", "openid " + EntraConfig.ReadScope);

    private static AuthorizationHandlerContext Context(string scheme, IReadOnlyList<Claim> claims)
    {
        var identity = new ClaimsIdentity(claims, scheme, EntraConfig.UserIdClaim, EntraConfig.RoleClaim);
        return new AuthorizationHandlerContext(
            [new EntraRoleRequirement()],
            new ClaimsPrincipal(identity),
            resource: null);
    }

    private sealed class FixedEntraOptions(EntraConfig value) : IOptionsMonitor<EntraConfig>
    {
        public EntraConfig CurrentValue => value;

        public EntraConfig Get(string? name) => value;

        public IDisposable OnChange(Action<EntraConfig, string?> listener) => EmptyDisposable.Instance;

        private sealed class EmptyDisposable : IDisposable
        {
            public static readonly EmptyDisposable Instance = new();

            public void Dispose()
            {
            }
        }
    }
}

public class EntraConfigTests
{
    [Fact]
    public void AcceptedAudiences_IncludesTheClientIdAndTheApplicationIdUri()
    {
        var fromUri = new EntraConfig { Audience = "api://4fe546c9-6e83-4503-8c5a-3ac7477afd88" };
        var fromClientId = new EntraConfig { Audience = "local-client-id" };

        Assert.Equal(
            [
                "api://4fe546c9-6e83-4503-8c5a-3ac7477afd88",
                "4fe546c9-6e83-4503-8c5a-3ac7477afd88",
                "api://4fe546c9-6e83-4503-8c5a-3ac7477afd88/Obligations.Read"
            ],
            fromUri.AcceptedAudiences());
        Assert.Equal(
            [
                "local-client-id",
                "api://local-client-id",
                "api://local-client-id/Obligations.Read"
            ],
            fromClientId.AcceptedAudiences());
    }

    [Fact]
    public void ResolvedIssuer_DropsTheWellKnownSuffix()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "http://localhost:3210/entra/.well-known/openid-configuration",
            Audience = "local-client-id"
        };

        Assert.Equal("http://localhost:3210/entra", config.ResolvedIssuer());
        Assert.Null(config.ValidationError());
    }

    [Fact]
    public void ResolvedIssuer_UsesTheConfiguredIssuer()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration",
            Issuer = "https://login.microsoftonline.com/tenant/v2.0/",
            Audience = "admin-client"
        };

        Assert.Equal("https://login.microsoftonline.com/tenant/v2.0", config.ResolvedIssuer());
    }

    [Fact]
    public void ValidationError_WhenMetadataHasNoWellKnownSuffix_AsksForAnIssuer()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "https://login.microsoftonline.com/tenant/v2.0",
            Audience = "admin-client"
        };

        Assert.Null(config.ResolvedIssuer());
        Assert.Equal(
            "Entra:Issuer could not be derived from Entra:MetadataAddress. Set Entra:Issuer.",
            config.ValidationError());
    }

    [Fact]
    public void ValidationError_WhenTheRoleIsBlank_SaysTheRoleIsRequired()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration",
            Audience = "admin-client",
            RequiredRole = " "
        };

        Assert.Equal(
            "Entra:RequiredRole is required when Entra is configured.",
            config.ValidationError());
    }

    [Fact]
    public void AcceptedAudiences_ReadsTheClientIdFromAScopedApplicationIdUri()
    {
        var config = new EntraConfig { Audience = "api://admin-client/Obligations.Read" };

        Assert.Equal(
            [
                "api://admin-client/Obligations.Read",
                "admin-client",
                "api://admin-client"
            ],
            config.AcceptedAudiences());
    }

    [Fact]
    public void AcceptedAudiences_IgnoresABlankAudience()
    {
        Assert.Empty(new EntraConfig { Audience = "   " }.AcceptedAudiences());
    }
}
