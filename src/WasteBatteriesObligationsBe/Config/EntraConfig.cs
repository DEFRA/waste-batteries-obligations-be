namespace WasteBatteriesObligationsBe.Config;

// Entra ID access tokens, used by the admin panel. Absent until MetadataAddress is set,
// in which case this API keeps accepting Defra ID only.
public sealed class EntraConfig
{
    public const string SectionName = "Entra";

    public const string OpenIdConfigurationSuffix = "/.well-known/openid-configuration";

    public const string RoleClaim = "roles";

    // Entra's object id. Identity.Name for an Entra caller.
    public const string UserIdClaim = "oid";

    // Accepted alongside the configured audience. The admin panel currently sends an ID token,
    // whose aud is the client id. An access token for the exposed API uses api://<client-id>
    // or api://<client-id>/Obligations.Read. scp is not required.
    public const string ReadScope = "Obligations.Read";

    // The admin panel's app role. An Entra token without it is signed in but not allowed.
    public const string DefaultRequiredRole = "admin";

    public string MetadataAddress { get; init; } = string.Empty;

    // aud the admin panel's access token carries. On CDP this is the Application ID URI
    // (api://<client-id>). The local stub's interactive token uses "default".
    public string Audience { get; init; } = string.Empty;

    // iss claim. When empty, derived from MetadataAddress by dropping the well-known suffix.
    public string? Issuer { get; init; }

    public bool RequireHttpsMetadata { get; init; } = true;

    public string RequiredRole { get; init; } = DefaultRequiredRole;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(MetadataAddress);

    public string? ResolvedIssuer()
    {
        if (!string.IsNullOrWhiteSpace(Issuer))
        {
            return NormalizeIssuer(Issuer);
        }

        if (string.IsNullOrWhiteSpace(MetadataAddress))
        {
            return null;
        }

        var metadata = MetadataAddress.Trim();
        if (!metadata.EndsWith(OpenIdConfigurationSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return NormalizeIssuer(metadata[..^OpenIdConfigurationSuffix.Length]);
    }

    // The configured audience, plus the other form Entra uses for the same app registration.
    public IReadOnlyList<string> AcceptedAudiences()
    {
        var audiences = new List<string>();
        Add(audiences, Audience);

        var clientId = ClientId();
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            Add(audiences, clientId);
            Add(audiences, "api://" + clientId);
            Add(audiences, "api://" + clientId + "/" + ReadScope);
        }

        return audiences;
    }

    // The client id, whether Audience is that id, api://<id>, or api://<id>/<scope>.
    public string? ClientId()
    {
        var audience = Audience.Trim();
        const string prefix = "api://";
        if (audience.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            audience = audience[prefix.Length..];
        }

        var slash = audience.IndexOf('/', StringComparison.Ordinal);
        if (slash >= 0)
        {
            audience = audience[..slash];
        }

        return string.IsNullOrWhiteSpace(audience) ? null : audience;
    }

    public string? ValidationError()
    {
        if (!IsConfigured)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(Audience))
        {
            return "Entra:Audience is required when Entra:MetadataAddress is set.";
        }

        if (string.IsNullOrWhiteSpace(RequiredRole))
        {
            return "Entra:RequiredRole is required when Entra is configured.";
        }

        if (ResolvedIssuer() is null)
        {
            return "Entra:Issuer could not be derived from Entra:MetadataAddress. Set Entra:Issuer.";
        }

        if (AcceptedAudiences().Count == 0)
        {
            return "Entra:Audience is required when Entra:MetadataAddress is set.";
        }

        return null;
    }

    private static string NormalizeIssuer(string issuer) => issuer.Trim().TrimEnd('/');

    private static void Add(List<string> audiences, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var audience = value.Trim();
        if (audiences.Exists(existing => string.Equals(existing, audience, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        audiences.Add(audience);
    }
}
