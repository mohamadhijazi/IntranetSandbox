using System.Text;
using System.Text.Encodings.Web;
using Intranet.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Intranet.Web.Security;

// Only the file access branches use this scheme. The password is a PAT, even for domain-qualified names.
public sealed class BasicPatAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder, PersonalAccessTokenValidator validator)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string ExplorerScheme = "ExplorerBasic";
    public const string WebDavScheme = "WebDavBasic";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!Request.IsHttps || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        string pair;
        try { pair = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..])); }
        catch (FormatException) { return Task.FromResult(AuthenticateResult.Fail("Malformed Basic credentials.")); }

        var separator = pair.IndexOf(':');
        if (separator <= 0 || pair.Any(char.IsControl))
            return Task.FromResult(AuthenticateResult.Fail("Malformed Basic credentials."));
        var password = pair[(separator + 1)..].Trim();
        if (password.Length == 0)
            return Task.FromResult(AuthenticateResult.Fail("Empty Basic password."));
        return validator.ValidateAsync(password, Scheme.Name, Context.RequestAborted);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Basic realm=\"Intranet WebDAV\", charset=\"UTF-8\"";
        return Task.CompletedTask;
    }
}
