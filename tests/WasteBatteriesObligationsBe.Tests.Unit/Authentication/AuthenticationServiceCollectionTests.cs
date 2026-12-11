using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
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
