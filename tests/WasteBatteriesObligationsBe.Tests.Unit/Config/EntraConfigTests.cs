using WasteBatteriesObligationsBe.Config;

namespace WasteBatteriesObligationsBe.Tests.Unit.Config;

public class EntraConfigTests
{
    [Fact]
    public void AcceptedAudiences_IncludesTheClientIdAndTheApplicationIdUri()
    {
        var fromUri = new EntraConfig { Audience = "api://4fe546c9-6e83-4503-8c5a-3ac7477afd88" };
        var fromClientId = new EntraConfig { Audience = "local-client-id" };

        Assert.Equal(
            [
                "api://4fe546c9-6e83-4503-8c5a-3ac7477afd88",
                "4fe546c9-6e83-4503-8c5a-3ac7477afd88",
                "api://4fe546c9-6e83-4503-8c5a-3ac7477afd88/Obligations.Read"
            ],
            fromUri.AcceptedAudiences());
        Assert.Equal(
            [
                "local-client-id",
                "api://local-client-id",
                "api://local-client-id/Obligations.Read"
            ],
            fromClientId.AcceptedAudiences());
    }

    [Fact]
    public void ResolvedIssuer_DropsTheWellKnownSuffix()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "http://localhost:3210/entra/.well-known/openid-configuration",
            Audience = "local-client-id"
        };

        Assert.Equal("http://localhost:3210/entra", config.ResolvedIssuer());
        Assert.Null(config.ValidationError());
    }

    [Fact]
    public void ResolvedIssuer_UsesTheConfiguredIssuer()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration",
            Issuer = "https://login.microsoftonline.com/tenant/v2.0/",
            Audience = "admin-client"
        };

        Assert.Equal("https://login.microsoftonline.com/tenant/v2.0", config.ResolvedIssuer());
    }

    [Fact]
    public void ValidationError_WhenMetadataHasNoWellKnownSuffix_AsksForAnIssuer()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "https://login.microsoftonline.com/tenant/v2.0",
            Audience = "admin-client"
        };

        Assert.Null(config.ResolvedIssuer());
        Assert.Equal(
            "Entra:Issuer could not be derived from Entra:MetadataAddress. Set Entra:Issuer.",
            config.ValidationError());
    }

    [Fact]
    public void ValidationError_WhenTheRoleIsBlank_SaysTheRoleIsRequired()
    {
        var config = new EntraConfig
        {
            MetadataAddress = "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration",
            Audience = "admin-client",
            RequiredRole = " "
        };

        Assert.Equal(
            "Entra:RequiredRole is required when Entra is configured.",
            config.ValidationError());
    }

    [Fact]
    public void AcceptedAudiences_ReadsTheClientIdFromAScopedApplicationIdUri()
    {
        var config = new EntraConfig { Audience = "api://admin-client/Obligations.Read" };

        Assert.Equal(
            [
                "api://admin-client/Obligations.Read",
                "admin-client",
                "api://admin-client"
            ],
            config.AcceptedAudiences());
    }

    [Fact]
    public void AcceptedAudiences_IgnoresABlankAudience()
    {
        Assert.Empty(new EntraConfig { Audience = "   " }.AcceptedAudiences());
    }
}
