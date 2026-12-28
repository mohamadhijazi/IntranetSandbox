using Intranet.Security;
using Microsoft.AspNetCore.Authentication;

namespace Intranet.Web.Security;

public sealed record SignInProvider(string Id, string Name, bool IsDefault = false);

public sealed class SignInProviders(IAuthenticationSchemeProvider schemes, SetupAuthentication setup, IConfiguration configuration)
{
    public async Task<SignInProvider[]> ListAsync()
    {
        var providers = (await schemes.GetAllSchemesAsync())
            .Where(scheme => scheme.DisplayName is not null && !SetupAuthentication.BrowserTypes.Any(type => SetupAuthentication.Scheme(type) == scheme.Name) &&
                scheme.Name is not ("IntranetSelector" or "IntranetCookie" or "PersonalAccessToken" or "Saml2" or SetupAuthentication.OidcScheme))
            .Select(scheme => new SignInProvider(scheme.Name, scheme.DisplayName!))
            .ToList();

        foreach (var provider in setup.Managed.Where(p => SetupAuthentication.BrowserTypes.Contains(p.Type) && p.Id != setup.Selected?.Id))
            providers.Add(new(SetupAuthentication.Scheme(provider.Type), provider.DisplayName, provider.IsDefault));
        if (setup.Oidc is { } oidc)
            providers.Add(new(SetupAuthentication.OidcScheme, oidc.DisplayName, true));
        if (setup.Directory is not null || configuration.GetValue<bool>("Authentication:Ldap:Enabled"))
            providers.Add(new("ldap", setup.Directory?.DisplayName ?? configuration["Authentication:Ldap:DisplayName"] ?? "Directory account", setup.Directory is not null));
        if (setup.SamlEnabled)
            providers.Add(new("Saml2", setup.Saml?.DisplayName ?? configuration["Authentication:Saml:DisplayName"] ?? "SAML 2.0", setup.Saml is not null));

        if (setup.Selected is { Type: "Configured" } selected)
        {
            var index = providers.FindIndex(provider => provider.Id == selected.Name);
            if (index >= 0) providers[index] = providers[index] with { IsDefault = true };
        }
        return providers.OrderByDescending(p => p.IsDefault).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
