using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json;
using WasteBatteriesObligationsBe.Authentication;

namespace WasteBatteriesObligationsBe.Tests.Unit.Authentication;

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
