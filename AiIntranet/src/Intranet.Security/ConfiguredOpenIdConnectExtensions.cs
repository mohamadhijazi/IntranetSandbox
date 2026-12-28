using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using Intranet.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.JsonWebTokens;
using Sustainsys.Saml2;
using Sustainsys.Saml2.AspNetCore2;
using Sustainsys.Saml2.Metadata;

namespace Intranet.Security;

public static class ConfiguredOpenIdConnectExtensions
{
    public static IServiceCollection AddConfiguredOpenIdConnectProviders(this IServiceCollection services, IConfiguration configuration)
    {
        var providers = configuration.GetSection("Authentication:OpenIdConnect:Providers").GetChildren()
            .Where(section => section.GetValue<bool>("Enabled"))
            .Select(section => new ProviderConfiguration(section.Key, section["DisplayName"] ?? section.Key, section["Authority"],
                section["ClientId"], section["ClientSecretSecretRef"], section["CallbackPath"],
                section.GetValue("AutoProvision", false), section.GetValue("RequireVerifiedEmail", true),
                section["EmailClaim"] ?? "email", section["SubjectClaim"] ?? "sub"))
            .ToList();

        AddBuiltInProvider(configuration.GetSection("Authentication:Microsoft"), "Microsoft",
            configuration["Authentication:Microsoft:Authority"] ??
            (string.IsNullOrWhiteSpace(configuration["Authentication:Microsoft:TenantId"]) ? null :
                $"https://login.microsoftonline.com/{Uri.EscapeDataString(configuration["Authentication:Microsoft:TenantId"]!)}/v2.0"), providers);
        AddBuiltInProvider(configuration.GetSection("Authentication:Google"), "Google", "https://accounts.google.com", providers);

        var authentication = services.AddAuthentication();
        foreach (var provider in providers)
        {
            if (string.IsNullOrWhiteSpace(provider.Authority) || !Uri.TryCreate(provider.Authority, UriKind.Absolute, out var authority) || authority.Scheme != Uri.UriSchemeHttps)
                throw new InvalidOperationException($"Authentication provider '{provider.Name}' must have a valid HTTPS authority.");
            if (string.IsNullOrWhiteSpace(provider.ClientId) || string.IsNullOrWhiteSpace(provider.SecretRef))
                throw new InvalidOperationException($"Authentication provider '{provider.Name}' must have a client id and an ISecretProvider secret reference.");

            authentication.AddOpenIdConnect(provider.Name, provider.DisplayName, options => ConfigureOidc(options, provider));
        }

        services.AddSingleton<SetupAuthentication>();
        services.AddSingleton<IAuthenticationSchemeProvider, IntranetSchemeProvider>();
        authentication.AddOpenIdConnect(SetupAuthentication.OidcScheme, _ => { });
        services.AddOptions<OpenIdConnectOptions>(SetupAuthentication.OidcScheme)
            .Configure<SetupAuthentication>((options, setup) =>
            {
                var provider = setup.Oidc ?? throw new InvalidOperationException("OpenID Connect is disabled.");
                ConfigureOidc(options, new ProviderConfiguration(provider.Name, provider.DisplayName, provider.Authority,
                    provider.ClientId, provider.SecretRef, SetupAuthentication.OidcCallback, provider.AutoProvision,
                    provider.RequireVerifiedEmail, provider.EmailClaim ?? "email", provider.SubjectClaim ?? "sub"));
            });

        foreach (var type in SetupAuthentication.BrowserTypes.Where(t => t != "OAuth2"))
        {
            var name = SetupAuthentication.Scheme(type);
            authentication.AddOpenIdConnect(name, _ => { });
            services.AddOptions<OpenIdConnectOptions>(name).Configure<SetupAuthentication>((options, setup) =>
            {
                var provider = setup.Managed.Single(p => p.Type == type);
                ConfigureOidc(options, new ProviderConfiguration(provider.Name, provider.DisplayName, provider.Authority,
                    provider.ClientId, provider.SecretRef, provider.CallbackPath, provider.AutoProvision,
                    provider.RequireVerifiedEmail, provider.EmailClaim ?? "email", provider.SubjectClaim ?? "sub"));
            });
        }
        ManagedOAuth.Register(services, authentication);
        authentication.AddSaml2("Saml2", _ => { });
        services.AddOptions<Saml2Options>("Saml2").Configure<SetupAuthentication>((options, setup) =>
        {
            var section = configuration.GetSection("Authentication:Saml");
            var provider = setup.Saml;
            ConfigureSaml(options, provider?.Name, provider?.ServiceProviderEntityId ?? section["ServiceProviderEntityId"],
                provider?.IdentityProviderEntityId ?? section["IdentityProviderEntityId"],
                provider?.MetadataLocation ?? section["MetadataLocation"]);
        });
        return services;
    }

    private static void ConfigureOidc(OpenIdConnectOptions options, ProviderConfiguration provider)
    {
        options.SignInScheme = "IntranetCookie";
        options.Authority = provider.Authority;
        options.ClientId = provider.ClientId;
        options.ResponseType = "code";
        options.UsePkce = true;
        options.SaveTokens = false;
        options.MapInboundClaims = false;
        options.CallbackPath = provider.CallbackPath ?? $"/signin-{Uri.EscapeDataString(provider.Name.ToLowerInvariant())}";
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");
        options.TokenValidationParameters = new TokenValidationParameters
        {
            NameClaimType = "name",
            ValidateIssuer = true
        };
        if (SharedMicrosoftAudience(provider.Authority) is { } audience)
            options.TokenValidationParameters.IssuerValidator = (issuer, token, _) => ValidateMicrosoftIssuer(issuer, token, audience);
        options.Events = new OpenIdConnectEvents
        {
            OnAuthorizationCodeReceived = async context =>
            {
                var secretProvider = context.HttpContext.RequestServices.GetRequiredService<ISecretProvider>();
                var secret = await secretProvider.GetSecretAsync(provider.SecretRef!, context.HttpContext.RequestAborted);
                if (context.TokenEndpointRequest is null) { context.Fail("Token exchange could not be initialized."); return; }
                context.TokenEndpointRequest.ClientSecret = secret;
            },
            OnTokenValidated = async context =>
            {
                var source = context.Principal;
                var subject = source?.FindFirst(provider.SubjectClaim)?.Value ?? source?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (SharedMicrosoftAudience(provider.Authority) is not null && subject is not null)
                    subject = source?.FindFirst("tid")?.Value + ":" + subject;
                var email = source?.FindFirst(provider.EmailClaim)?.Value ?? source?.FindFirst(ClaimTypes.Email)?.Value;
                var verifiedValue = source?.FindFirst("email_verified")?.Value;
                var verified = bool.TryParse(verifiedValue, out var isVerified) && isVerified;
                var displayName = source?.FindFirst("name")?.Value ?? source?.Identity?.Name;
                var provisioner = context.HttpContext.RequestServices.GetRequiredService<ExternalLoginProvisioner>();
                var principal = await provisioner.ProvisionAsync(provider.Name, subject ?? string.Empty, email, verified,
                    displayName, provider.AutoProvision, provider.RequireVerifiedEmail, context.HttpContext.RequestAborted);
                if (principal is null) { context.Fail("This external account is not permitted to sign in."); return; }
                context.Principal = principal;
            },
            OnRemoteFailure = context =>
            {
                context.HandleResponse();
                context.Response.Redirect("/login?error=external");
                return Task.CompletedTask;
            }
        };
    }

    private static string? SharedMicrosoftAudience(string? authority)
    {
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !uri.Host.Equals("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase))
            return null;
        var segments = uri.AbsolutePath.Trim('/').Split('/');
        return segments.Length == 2 && segments[1].Equals("v2.0", StringComparison.OrdinalIgnoreCase) &&
            new[] { "common", "organizations", "consumers" }.Contains(segments[0], StringComparer.OrdinalIgnoreCase)
            ? segments[0].ToLowerInvariant() : null;
    }

    private static string ValidateMicrosoftIssuer(string issuer, SecurityToken token, string audience)
    {
        var claims = token switch
        {
            JsonWebToken web => web.Claims,
            JwtSecurityToken jwt => jwt.Claims,
            _ => []
        };
        var rawTenant = claims.FirstOrDefault(claim => claim.Type == "tid")?.Value;
        if (!Guid.TryParse(rawTenant, out var tenant)) throw new SecurityTokenInvalidIssuerException("Microsoft tenant is missing.");
        var personalTenant = Guid.Parse("9188040d-6c67-4c5b-b112-36a304b66dad");
        if (audience == "consumers" && tenant != personalTenant || audience == "organizations" && tenant == personalTenant)
            throw new SecurityTokenInvalidIssuerException("Microsoft account is outside the configured audience.");
        var expected = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        if (!string.Equals(issuer, expected, StringComparison.OrdinalIgnoreCase))
            throw new SecurityTokenInvalidIssuerException("Microsoft issuer does not match the tenant.");
        return issuer;
    }

    private static void ConfigureSaml(Saml2Options options, string? providerName, string? serviceProviderEntityId,
        string? identityProviderEntityId, string? metadataLocation)
    {
        if (!Uri.TryCreate(serviceProviderEntityId, UriKind.Absolute, out var spUri) || spUri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(identityProviderEntityId) ||
            !Uri.TryCreate(metadataLocation, UriKind.Absolute, out var metadataUri) || metadataUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("SAML requires HTTPS service-provider and identity-provider metadata configuration.");

        options.SPOptions.EntityId = new EntityId(serviceProviderEntityId!);
        options.IdentityProviders.Add(new Sustainsys.Saml2.IdentityProvider(
            new EntityId(identityProviderEntityId), options.SPOptions)
        {
            MetadataLocation = metadataLocation,
            LoadMetadata = true
        });
        var providerId = providerName ?? $"SAML:{identityProviderEntityId}";
        options.Notifications.AcsCommandResultCreated = (result, _) =>
        {
            if (result.Principal?.Identity is ClaimsIdentity identity)
                identity.AddClaim(new Claim("intranet:saml_pending", providerId));
        };
    }

    private static void AddBuiltInProvider(IConfigurationSection section, string name, string? authority, List<ProviderConfiguration> providers)
    {
        if (!section.GetValue<bool>("Enabled")) return;
        providers.Add(new ProviderConfiguration(name, section["DisplayName"] ?? name, section["Authority"] ?? authority,
            section["ClientId"], section["ClientSecretSecretRef"], section["CallbackPath"],
            section.GetValue("AutoProvision", true), section.GetValue("RequireVerifiedEmail", name == "Google"),
            section["EmailClaim"] ?? "email", section["SubjectClaim"] ?? "sub"));
    }

    private sealed record ProviderConfiguration(string Name, string? DisplayName, string? Authority, string? ClientId,
        string? SecretRef, string? CallbackPath, bool AutoProvision, bool RequireVerifiedEmail, string EmailClaim, string SubjectClaim);
}
