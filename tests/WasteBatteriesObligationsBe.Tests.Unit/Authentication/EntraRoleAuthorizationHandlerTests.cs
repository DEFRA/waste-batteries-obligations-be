using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using WasteBatteriesObligationsBe.Authentication;
using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.Tests.Unit.Authentication;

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

    private static EntraRoleAuthorizationHandler Handler() =>
        new(new FixedEntraOptions(new EntraConfig { RequiredRole = "admin" }));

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
