using System.Security.Claims;
using Intranet.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Intranet.Security;

public sealed class CookieAccountValidationEvents(IUserAccountStore users, ExternalLoginProvisioner externalLogins,
    IConfiguration configuration, SetupAuthentication setup) : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var rawId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (context.Principal?.FindFirstValue("intranet:saml_pending") is { } provider)
        {
            var section = configuration.GetSection("Authentication:Saml");
            var subject = context.Principal.FindFirstValue("saml2:nameid") ?? context.Principal.FindFirstValue("NameID") ??
                context.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var email = context.Principal.FindFirstValue(ClaimTypes.Email) ?? context.Principal.FindFirstValue("email");
            var trusted = setup.Saml?.TrustEmailClaim ?? section.GetValue("TrustEmailClaim", false);
            var localPrincipal = setup.SamlEnabled ? await externalLogins.ProvisionAsync(provider, subject ?? string.Empty, email,
                trusted, context.Principal.Identity?.Name, setup.Saml?.AutoProvision ?? section.GetValue("AutoProvision", false),
                trusted, context.HttpContext.RequestAborted) : null;
            if (localPrincipal is not null)
            {
                context.ReplacePrincipal(localPrincipal);
                context.ShouldRenew = true;
                return;
            }
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(context.Scheme.Name);
            return;
        }

        if (!Guid.TryParse(rawId, out var userId) || await users.FindByIdAsync(userId, context.HttpContext.RequestAborted) is not { IsActive: true })
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(context.Scheme.Name);
        }
    }
}
