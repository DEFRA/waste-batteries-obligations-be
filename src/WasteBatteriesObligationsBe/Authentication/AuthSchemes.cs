namespace WasteBatteriesObligationsBe.Authentication;

public static class AuthSchemes
{
    // The existing Defra ID bearer handler. JwtBearerDefaults.AuthenticationScheme is this name.
    public const string DefraId = "Bearer";

    // Entra ID access tokens from the admin panel. A separate handler, because the
    // signing keys and audience are not Defra ID's.
    public const string Entra = "Entra";

    // Default scheme. Reads the token's issuer and forwards to Defra ID or Entra.
    // One scheme, so a route that requires a signed-in caller accepts either issuer.
    public const string Selector = "DefraIdOrEntra";
}
