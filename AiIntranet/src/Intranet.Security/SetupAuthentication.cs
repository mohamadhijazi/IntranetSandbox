using Intranet.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Sustainsys.Saml2.AspNetCore2;

namespace Intranet.Security;

public sealed class SetupAuthentication(IConfiguration configuration,
    IOptionsMonitorCache<OpenIdConnectOptions> oidcCache, IOptionsMonitorCache<OAuthOptions> oauthCache, IOptionsMonitorCache<Saml2Options> samlCache)
{
    public const string OidcScheme = "IntranetOidc";
    public const string OidcCallback = "/signin-intranet";

    public static readonly string[] BrowserTypes = ["Microsoft", "Google", "Oidc", "OAuth2"];
    public static readonly string[] Types = ["Microsoft", "Google", "Oidc", "OAuth2", "Saml", "Ldap"];
    public static string Scheme(string type) => "Managed" + type;
    public static string Callback(string type) => "/signin-admin-" + type.ToLowerInvariant();
    private volatile AuthProviderConfig[] _managed = [];
    public IReadOnlyList<AuthProviderConfig> Managed => _managed;
    public void ApplyManaged(IEnumerable<AuthProviderConfig> providers)
    {
        _managed = providers.Where(p => p.Enabled && p.Managed && Types.Contains(p.Type)).ToArray();
        foreach (var type in BrowserTypes) oidcCache.TryRemove(Scheme(type));
        oauthCache.TryRemove(Scheme("OAuth2"));
        samlCache.TryRemove("Saml2");
    }

    private volatile AuthProviderConfig? _selected;
    public AuthProviderConfig? Selected => _selected;
    public AuthProviderConfig? Directory => Selected is { Type: "Ldap" } provider ? provider : _managed.FirstOrDefault(p => p.Type == "Ldap");
    public AuthProviderConfig? Saml => Selected is { Type: "Saml" } provider ? provider : _managed.FirstOrDefault(p => p.Type == "Saml");
    public AuthProviderConfig? Oidc => Selected is { Type: "Microsoft" or "Google" or "Oidc" } provider ? provider : null;
    public bool SamlEnabled => Saml is not null || configuration.GetValue<bool>("Authentication:Saml:Enabled");

    public void Apply(AuthProviderConfig? provider)
    {
        _selected = provider;
        oidcCache.TryRemove(OidcScheme);
        samlCache.TryRemove("Saml2");
    }
}

// Request handlers are normally initialized on every request. Only initialize the
// optional handlers on their callback paths, so offline metadata cannot block local login.
public sealed class IntranetSchemeProvider(IOptions<AuthenticationOptions> options, IHttpContextAccessor accessor,
    SetupAuthentication authentication) : AuthenticationSchemeProvider(options)
{
    public override async Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync()
    {
        var path = accessor.HttpContext?.Request.Path ?? PathString.Empty;
        var handlers = await base.GetRequestHandlerSchemesAsync();
        return handlers.Where(scheme => scheme.Name switch
        {
            SetupAuthentication.OidcScheme => authentication.Oidc is not null && path.Equals(SetupAuthentication.OidcCallback),
            "Saml2" => authentication.SamlEnabled && path.StartsWithSegments("/Saml2"),
            _ when SetupAuthentication.BrowserTypes.Any(type => SetupAuthentication.Scheme(type) == scheme.Name) =>
                authentication.Managed.Any(p => scheme.Name == SetupAuthentication.Scheme(p.Type) && path.Equals(p.CallbackPath)),
            _ => true
        });
    }
}
