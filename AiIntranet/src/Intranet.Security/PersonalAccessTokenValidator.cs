using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Intranet.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;

namespace Intranet.Security;

public sealed class PersonalAccessTokenValidator(
    IPersonalAccessTokenStore tokens, IUserAccountStore users, ILogger<PersonalAccessTokenValidator> logger)
{
    public async Task<AuthenticateResult> ValidateAsync(string rawToken, string scheme, CancellationToken ct)
    {
        var separator = rawToken.IndexOf('.');
        if (rawToken.Length > 512 || separator < 8 || separator == rawToken.Length - 1)
            return Reject("invalid format");
        var token = await tokens.FindByPrefixAsync(rawToken[..separator], ct);
        if (token is null) return Reject("unknown prefix");
        if (token.RevokedUtc is not null) return Reject("revoked");
        if (token.ExpiresUtc is { } expiry && expiry <= DateTimeOffset.UtcNow) return Reject("expired");
        var candidate = Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant());
        var expected = Encoding.UTF8.GetBytes(token.TokenHash);
        if (!CryptographicOperations.FixedTimeEquals(expected, candidate)) return Reject("credential mismatch");

        var claims = new List<Claim> { new("scope", token.Scopes), new("pat_prefix", token.Prefix) };
        if (Guid.TryParse(token.OwnerUserId, out var userId))
        {
            var user = await users.FindByIdAsync(userId, ct);
            if (user is not { IsActive: true }) return Reject("inactive account");
            claims.Add(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")));
            claims.Add(new Claim(ClaimTypes.Name, user.UserName));
        }
        else if (token.ServiceAccountId is not null)
        {
            claims.Add(new Claim(ClaimTypes.NameIdentifier, token.ServiceAccountId));
            claims.Add(new Claim("principal_type", "service_account"));
        }
        else return Reject("invalid owner");
        if (token.SiteId is { } siteId) claims.Add(new Claim("site_id", siteId.ToString("D")));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, scheme));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, scheme));

        AuthenticateResult Reject(string reason)
        {
            logger.LogInformation("Access denied for {Scheme} ({Reason})", scheme, reason);
            return AuthenticateResult.Fail("Invalid access token.");
        }
    }
}
