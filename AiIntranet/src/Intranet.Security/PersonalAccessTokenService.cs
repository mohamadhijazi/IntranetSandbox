using System.Security.Cryptography;
using System.Text;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Security;

public sealed class PersonalAccessTokenService(IPersonalAccessTokenStore tokens)
{
    public async Task<(PersonalAccessToken Metadata, string Token)> CreateAsync(
        string? ownerUserId, string? serviceAccountId, IEnumerable<string> scopes, Guid? siteId,
        DateTimeOffset? expiresUtc, CancellationToken ct)
    {
        if ((ownerUserId is null) == (serviceAccountId is null)) throw new ArgumentException("A PAT must have exactly one owner.");
        var random = RandomNumberGenerator.GetBytes(32);
        var secret = Convert.ToBase64String(random).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        CryptographicOperations.ZeroMemory(random);
        var prefix = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        var rawToken = $"{prefix}.{secret}";
        var metadata = new PersonalAccessToken
        {
            Id = Guid.NewGuid(), OwnerUserId = ownerUserId, ServiceAccountId = serviceAccountId,
            Prefix = prefix, TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant(),
            Scopes = string.Join(' ', scopes.Distinct(StringComparer.Ordinal)), SiteId = siteId, ExpiresUtc = expiresUtc
        };
        await tokens.AddAsync(metadata, ct);
        return (metadata, rawToken);
    }
}
