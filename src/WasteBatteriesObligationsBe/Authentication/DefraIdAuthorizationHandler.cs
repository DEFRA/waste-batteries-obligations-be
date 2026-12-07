using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.Authentication;

// Marker. The default and fallback policies. An Entra caller fails even with Obligations.Read.
public sealed class DefraIdRequirement : IAuthorizationRequirement;

// Succeeds for an authenticated Defra ID caller. An Entra caller fails.
public sealed class DefraIdAuthorizationHandler(IOptionsMonitor<EntraConfig> entra)
    : AuthorizationHandler<DefraIdRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        DefraIdRequirement requirement)
    {
        if (context.User.Identities.Any(identity => identity.IsAuthenticated)
            && !context.User.Identities.Any(identity => EntraCaller.Is(identity, entra.CurrentValue)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
