using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.Authentication;

// Marker. The role value lives on EntraConfig so a config change does not rebuild the policy.
public sealed class EntraRoleRequirement : IAuthorizationRequirement;

// Defra ID callers are unchanged. An Entra caller must hold the admin panel's app role
// and the Obligations.Read delegated scope. An ID token has the role and no scp, so it is refused.
// The claims stay "roles" and "scp" because MapInboundClaims is off on the Entra handler.
public sealed class EntraRoleAuthorizationHandler(IOptionsMonitor<EntraConfig> entra)
    : AuthorizationHandler<EntraRoleRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        EntraRoleRequirement requirement)
    {
        var entraCaller = context.User.Identities.Any(identity => EntraCaller.Is(identity, entra.CurrentValue));
        if (!entraCaller || context.User.Identities.Any(HasAccess))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    private bool HasAccess(ClaimsIdentity identity) =>
        identity.HasClaim(EntraConfig.RoleClaim, entra.CurrentValue.RequiredRole)
        && identity.Claims.Any(claim =>
            claim.Type == "scp"
            && claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Contains(EntraConfig.ReadScope, StringComparer.Ordinal));
}

// JwtBearer does not put the scheme name on the identity. Entra tokens carry tid,
// or an iss that matches this environment's Entra issuer. Defra ID tokens do not.
internal static class EntraCaller
{
    public static bool Is(ClaimsIdentity identity, EntraConfig entra)
    {
        if (!identity.IsAuthenticated)
        {
            return false;
        }

        if (string.Equals(identity.AuthenticationType, AuthSchemes.Entra, StringComparison.Ordinal))
        {
            return true;
        }

        if (identity.HasClaim(claim => claim.Type == "tid" && !string.IsNullOrWhiteSpace(claim.Value)))
        {
            return true;
        }

        var issuer = entra.ResolvedIssuer();
        return issuer is not null
            && identity.HasClaim(claim =>
                claim.Type == "iss"
                && string.Equals(claim.Value.Trim().TrimEnd('/'), issuer, StringComparison.OrdinalIgnoreCase));
    }
}
