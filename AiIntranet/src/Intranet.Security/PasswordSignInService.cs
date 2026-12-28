using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace Intranet.Security;

public sealed class PasswordSignInService(IUserAccountStore users)
{
    private readonly PasswordHasher<UserEntity> _hasher = new();

    public async Task<UserEntity?> ValidateAsync(string userName, string password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password)) return null;
        try
        {
            var user = await users.FindByNameAsync(userName.Trim().ToUpperInvariant(), ct);
            if (user is not { IsActive: true } || string.IsNullOrWhiteSpace(user.PasswordHash)) return null;
            var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
            return result == PasswordVerificationResult.Failed ? null : user;
        }
        catch
        {
            return null;
        }
    }

    public string HashPassword(UserEntity user, string password) => _hasher.HashPassword(user, password);
}
