using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.Authentication;

// Marker. The role value lives on EntraConfig so a config change does not rebuild the policy.
public sealed class EntraRoleRequirement : IAuthorizationRequirement;

// Defra ID callers are unchanged. An Entra caller must hold the admin panel's app role.
// The claim stays "roles" because MapInboundClaims is off on the Entra handler.
public sealed class EntraRoleAuthorizationHandler(IOptionsMonitor<EntraConfig> entra)
    : AuthorizationHandler<EntraRoleRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        EntraRoleRequirement requirement)
    {
        var entraCaller = context.User.Identities.Any(IsEntra);
        if (!entraCaller
            || context.User.Identities.Any(identity =>
                identity.HasClaim(EntraConfig.RoleClaim, entra.CurrentValue.RequiredRole)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    // JwtBearer does not put the scheme name on the identity. Entra tokens carry tid,
    // or an iss that matches this environment's Entra issuer. Defra ID tokens do not.
    private bool IsEntra(ClaimsIdentity identity)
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

        var issuer = entra.CurrentValue.ResolvedIssuer();
        return issuer is not null
            && identity.HasClaim(claim =>
                claim.Type == "iss"
                && string.Equals(claim.Value.Trim().TrimEnd('/'), issuer, StringComparison.OrdinalIgnoreCase));
    }
}
