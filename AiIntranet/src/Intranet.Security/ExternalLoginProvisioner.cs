using System.Security.Claims;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Security;

public sealed class ExternalLoginProvisioner(IUserAccountStore users)
{
    public async Task<ClaimsPrincipal?> ProvisionAsync(string provider, string subject, string? email,
        bool emailVerified, string? displayName, bool autoProvision, bool requireVerifiedEmail, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(subject)) return null;
        var user = await users.FindByExternalLoginAsync(provider, subject, ct);
        if (user is null)
        {
            if (!autoProvision || requireVerifiedEmail && !emailVerified) return null;
            var normalizedEmail = emailVerified ? email?.Trim() : null;
            if (emailVerified && !string.IsNullOrWhiteSpace(normalizedEmail))
            {
                user = await users.FindByNameAsync(normalizedEmail.ToUpperInvariant(), ct);
                // A matching email alone cannot grant access to a local administrator.
                if (user is { IsActive: false } || user?.Roles.Contains("GlobalAdmin") == true) return null;
            }

            if (user is null)
            {
                var baseName = !string.IsNullOrWhiteSpace(normalizedEmail) ? normalizedEmail : $"{provider}-{subject}";
                var userName = baseName.Trim();
                if (userName.Length > 120) userName = userName[..120];
                var normalizedName = userName.ToUpperInvariant();
                var collision = await users.FindByNameAsync(normalizedName, ct);
                if (collision is not null)
                {
                    userName = $"{provider}-{subject}";
                    if (userName.Length > 120) userName = userName[..120];
                    normalizedName = userName.ToUpperInvariant();
                    if (await users.FindByNameAsync(normalizedName, ct) is not null) return null;
                }
                user = new UserEntity
                {
                    Id = Guid.NewGuid(), UserName = userName, NormalizedUserName = normalizedName,
                    Email = normalizedEmail, CreatedUtc = DateTimeOffset.UtcNow
                };
            }

            user.ExternalLogins ??= new Dictionary<string, string>(StringComparer.Ordinal);
            user.ExternalLogins[provider] = subject;
            if (!user.IsActive) return null;
            await users.UpsertAsync(user, ct);
        }

        user.ExternalLogins ??= new Dictionary<string, string>(StringComparer.Ordinal);
        if (!user.IsActive) return null;
        var identity = new ClaimsIdentity("IntranetCookie");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.UserName));
        identity.AddClaim(new Claim("intranet:auth_provider", provider));
        foreach (var role in user.Roles) identity.AddClaim(new Claim(ClaimTypes.Role, role));
        return new ClaimsPrincipal(identity);
    }
}
