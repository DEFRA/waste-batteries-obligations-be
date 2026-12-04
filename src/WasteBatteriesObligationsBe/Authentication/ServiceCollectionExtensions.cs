using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Diagnostics.CodeAnalysis;
using WasteBatteriesObligationsBe.Config;
using WasteBatteriesObligationsBe.Utils.Http;

namespace WasteBatteriesObligationsBe.Authentication;

[ExcludeFromCodeCoverage]
public static class ServiceCollectionExtensions
{
    // Makes RequestRefresh mark the cache stale, so the validation retry waits for the new keys.
    // The default refresh returns the cached keys and continues on a background thread, so the
    // request that noticed the new kid is still rejected. The wait between reads is config.
    private const string UpdateConfigAsBlockingSwitch = "Switch.Microsoft.IdentityModel.UpdateConfigAsBlocking";

    public static IServiceCollection AddAuthenticationAuthorization(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // The handler caches the issuer's signing keys. On a kid mismatch it re-reads them and
        // checks this request again. Jwt:AutomaticRefreshInterval and Jwt:RefreshInterval set the cadence.
        AppContext.SetSwitch(UpdateConfigAsBlockingSwitch, true);

        var jwtConfig = configuration.GetRequiredSection("Jwt").Get<JwtConfig>()
                        ?? throw new InvalidOperationException("Jwt configuration is required.");

        services
            .AddOptions<JwtConfig>()
            .Bind(configuration.GetRequiredSection("Jwt"))
            .ValidateDataAnnotations()
            .Validate(config => !string.IsNullOrWhiteSpace(config.MetadataAddress), "Jwt:MetadataAddress is required.")
            .Validate(config => !string.IsNullOrWhiteSpace(config.Audience), "Jwt:Audience is required.")
            .Validate(
                config => config.AutomaticRefreshInterval >= JwtConfig.MinimumAutomaticRefreshInterval,
                $"Jwt:AutomaticRefreshInterval must be at least {JwtConfig.MinimumAutomaticRefreshInterval:c}.")
            .Validate(
                config => config.RefreshInterval >= JwtConfig.MinimumRefreshInterval,
                $"Jwt:RefreshInterval must be at least {JwtConfig.MinimumRefreshInterval:c}.")
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<EntraConfig>, EntraConfigValidator>();
        services
            .AddOptions<EntraConfig>()
            .Bind(configuration.GetSection(EntraConfig.SectionName))
            .ValidateOnStart();

        var entra = configuration.GetSection(EntraConfig.SectionName).Get<EntraConfig>() ?? new EntraConfig();
        var entraIssuer = entra.IsConfigured ? entra.ResolvedIssuer() : null;

        var authentication = services
            .AddAuthentication(AuthSchemes.Selector)
            .AddPolicyScheme(AuthSchemes.Selector, "Defra ID or Entra ID", options =>
            {
                // The issuer is not verified here. The chosen handler checks the signature.
                options.ForwardDefaultSelector = context =>
                    BearerSchemeSelector.Select(context.Request, entraIssuer);
            })
            .AddJwtBearer(AuthSchemes.DefraId, options =>
            {
                options.MetadataAddress = jwtConfig.MetadataAddress;
                options.Audience = jwtConfig.Audience;
                options.RequireHttpsMetadata = jwtConfig.RequireHttpsMetadata;
                options.MapInboundClaims = false;
                options.RefreshOnIssuerKeyNotFound = true;
                options.AutomaticRefreshInterval = jwtConfig.AutomaticRefreshInterval;
                options.RefreshInterval = jwtConfig.RefreshInterval;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    NameClaimType = jwtConfig.UserIdClaim
                };
            });

        if (entraIssuer is not null)
        {
            // Signing keys are on login.microsoftonline.com, outside the VPC. The configurer
            // sends that request through the platform proxy. Options are built lazily, so this
            // does not call Entra at startup.
            authentication.AddJwtBearer(AuthSchemes.Entra, _ => { });
            services.AddSingleton<IConfigureOptions<JwtBearerOptions>, EntraJwtBearerConfigurer>();
        }

        // Defra ID is the default and the fallback, so a new route refuses an Entra token
        // until it opts in with AuthPolicies.Entra. That policy still accepts Defra ID.
        services.AddSingleton<IAuthorizationHandler, EntraRoleAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, DefraIdAuthorizationHandler>();
        var defraId = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new DefraIdRequirement())
            .Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(defraId)
            .SetFallbackPolicy(defraId)
            .AddPolicy(AuthPolicies.Entra, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new EntraRoleRequirement()));

        return services;
    }

    [ExcludeFromCodeCoverage]
    private sealed class EntraConfigValidator : IValidateOptions<EntraConfig>
    {
        public ValidateOptionsResult Validate(string? name, EntraConfig options)
        {
            var error = options.ValidationError();
            return error is null ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(error);
        }
    }
}

internal sealed class EntraJwtBearerConfigurer(
    IOptions<EntraConfig> entra,
    IOptions<JwtConfig> jwt,
    ILoggerFactory loggerFactory) : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        if (!string.Equals(name, AuthSchemes.Entra, StringComparison.Ordinal))
        {
            return;
        }

        var config = entra.Value;
        options.MetadataAddress = config.MetadataAddress;
        options.Audience = config.Audience;
        options.RequireHttpsMetadata = config.RequireHttpsMetadata;
        options.MapInboundClaims = false;
        options.RefreshOnIssuerKeyNotFound = true;
        options.AutomaticRefreshInterval = jwt.Value.AutomaticRefreshInterval;
        options.RefreshInterval = jwt.Value.RefreshInterval;
        options.BackchannelHttpHandler = ProxyHttpMessageHandler.Create(loggerFactory);
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidAudiences = config.AcceptedAudiences(),
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            NameClaimType = EntraConfig.UserIdClaim,
            RoleClaimType = EntraConfig.RoleClaim
        };
    }
}
