using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;

namespace WasteBatteriesObligationsBe.Authentication;

// Picks the handler from the unverified issuer. Signature, audience and lifetime are
// checked by that handler. A token that cannot be read is left to Defra ID, which rejects it.
internal static class BearerSchemeSelector
{
    private static readonly string[] s_entraHosts = ["login.microsoftonline.com", "sts.windows.net"];

    public static string Select(HttpRequest request, string? entraIssuer) =>
        Select(request.Headers.Authorization.ToString(), entraIssuer);

    public static string Select(string? authorization, string? entraIssuer)
    {
        if (string.IsNullOrWhiteSpace(entraIssuer))
        {
            return AuthSchemes.DefraId;
        }

        var token = Read(authorization);
        if (token is null)
        {
            return AuthSchemes.DefraId;
        }

        return IsEntraIssuer(token.Issuer, entraIssuer) ? AuthSchemes.Entra : AuthSchemes.DefraId;
    }

    internal static bool IsEntraIssuer(string? tokenIssuer, string entraIssuer)
    {
        if (string.IsNullOrWhiteSpace(tokenIssuer))
        {
            return false;
        }

        if (string.Equals(Normalize(tokenIssuer), Normalize(entraIssuer), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // v1 tokens use sts.windows.net and v2 tokens use login.microsoftonline.com.
        // The handler still requires the issuer from this environment's metadata.
        if (!Uri.TryCreate(tokenIssuer, UriKind.Absolute, out var issuer))
        {
            return false;
        }

        return s_entraHosts.Any(host => issuer.Host.Equals(host, StringComparison.OrdinalIgnoreCase));
    }

    private static JwtSecurityToken? Read(string? authorization)
    {
        const string prefix = "Bearer ";
        if (string.IsNullOrWhiteSpace(authorization)
            || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = authorization[prefix.Length..].Trim();
        if (token.Length == 0)
        {
            return null;
        }

        try
        {
            return new JwtSecurityTokenHandler().ReadJwtToken(token);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (SecurityTokenException)
        {
            return null;
        }
    }

    private static string Normalize(string issuer) => issuer.Trim().TrimEnd('/');
}
