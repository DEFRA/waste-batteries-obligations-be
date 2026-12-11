using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using WasteBatteriesObligationsBe.Authentication;
using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.Tests.Unit.Authentication;

public class DefraIdAuthorizationHandlerTests
{
    [Fact]
    public async Task HandleAsync_RefusesAnEntraCallerOnTheDefraIdPolicy()
    {
        var context = Context(AuthSchemes.Entra, [new Claim(EntraConfig.RoleClaim, "admin"), ReadScope()]);

        await Handler().HandleAsync(context);

        Assert.False(context.HasSucceeded);
    }

    [Fact]
    public async Task HandleAsync_AllowsDefraIdOnTheDefraIdPolicy()
    {
        var context = Context(AuthSchemes.DefraId, []);

        await Handler().HandleAsync(context);

        Assert.True(context.HasSucceeded);
    }

    private static DefraIdAuthorizationHandler Handler() =>
        new(new FixedEntraOptions(new EntraConfig { RequiredRole = "admin" }));

    private static Claim ReadScope() => new("scp", "openid " + EntraConfig.ReadScope);

    private static AuthorizationHandlerContext Context(string scheme, IReadOnlyList<Claim> claims)
    {
        var identity = new ClaimsIdentity(claims, scheme, EntraConfig.UserIdClaim, EntraConfig.RoleClaim);
        return new AuthorizationHandlerContext(
            [new DefraIdRequirement()],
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
