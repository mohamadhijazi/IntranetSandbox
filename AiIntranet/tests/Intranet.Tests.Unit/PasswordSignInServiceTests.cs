using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Security;
using Microsoft.AspNetCore.Identity;
using Xunit;

namespace Intranet.Tests.Unit;

public sealed class PasswordSignInServiceTests
{
    [Fact]
    public async Task Admin_credentials_validate_successfully()
    {
        var adminId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var adminHash = new PasswordHasher<UserEntity>().HashPassword(new UserEntity
        {
            Id = adminId,
            UserName = "admin",
            NormalizedUserName = "ADMIN"
        }, "admin");
        var adminUser = new UserEntity
        {
            Id = adminId,
            UserName = "admin",
            NormalizedUserName = "ADMIN",
            Email = "admin@intranet.local",
            PasswordHash = adminHash,
            Roles = ["GlobalAdmin"],
            IsActive = true,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        var store = new SeedingUserAccountStore(adminUser);
        var service = new PasswordSignInService(store);
        var result = await service.ValidateAsync("admin", "admin", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(adminId, result.Id);
        Assert.True(result.IsActive);
        Assert.Contains("GlobalAdmin", result.Roles);
    }

    [Fact]
    public async Task User1_credentials_validate_successfully()
    {
        var user1Id = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var user1Hash = new PasswordHasher<UserEntity>().HashPassword(new UserEntity
        {
            Id = user1Id,
            UserName = "user1",
            NormalizedUserName = "USER1"
        }, "user1");
        var user1 = new UserEntity
        {
            Id = user1Id,
            UserName = "user1",
            NormalizedUserName = "USER1",
            Email = "user1@intranet.local",
            PasswordHash = user1Hash,
            Roles = ["Member"],
            IsActive = true,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        var store = new SeedingUserAccountStore(user1);
        var service = new PasswordSignInService(store);
        var result = await service.ValidateAsync("user1", "user1", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(user1Id, result.Id);
        Assert.True(result.IsActive);
        Assert.Contains("Member", result.Roles);
    }

    [Fact]
    public async Task Wrong_password_returns_null()
    {
        var adminId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var adminHash = new PasswordHasher<UserEntity>().HashPassword(new UserEntity
        {
            Id = adminId,
            UserName = "admin",
            NormalizedUserName = "ADMIN"
        }, "admin");
        var adminUser = new UserEntity
        {
            Id = adminId,
            UserName = "admin",
            NormalizedUserName = "ADMIN",
            PasswordHash = adminHash,
            IsActive = true,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        var store = new SeedingUserAccountStore(adminUser);
        var service = new PasswordSignInService(store);
        var result = await service.ValidateAsync("admin", "wrongpassword", CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Inactive_user_returns_null()
    {
        var adminId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var adminHash = new PasswordHasher<UserEntity>().HashPassword(new UserEntity
        {
            Id = adminId,
            UserName = "admin",
            NormalizedUserName = "ADMIN"
        }, "admin");
        var adminUser = new UserEntity
        {
            Id = adminId,
            UserName = "admin",
            NormalizedUserName = "ADMIN",
            PasswordHash = adminHash,
            IsActive = false,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        var store = new SeedingUserAccountStore(adminUser);
        var service = new PasswordSignInService(store);
        var result = await service.ValidateAsync("admin", "admin", CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Nonexistent_user_returns_null()
    {
        var store = new SeedingUserAccountStore();
        var service = new PasswordSignInService(store);
        var result = await service.ValidateAsync("unknown", "password", CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public void HashPassword_produces_verifiable_hash()
    {
        var service = new PasswordSignInService(new SeedingUserAccountStore());
        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            UserName = "test",
            NormalizedUserName = "TEST",
            IsActive = true,
            CreatedUtc = DateTimeOffset.UtcNow
        };
        var hash = service.HashPassword(user, "testpassword");

        Assert.NotNull(hash);
        Assert.NotEmpty(hash);
        Assert.StartsWith("AQAAAAIAAYagAAAA", hash);
    }

    private sealed class SeedingUserAccountStore : IUserAccountStore
    {
        private UserEntity? _user;

        public SeedingUserAccountStore(UserEntity? user = null) => _user = user;

        public Task<UserEntity?> FindByNameAsync(string normalizedUserName, CancellationToken ct) =>
            Task.FromResult(_user is { NormalizedUserName: var n } && string.Equals(n, normalizedUserName, StringComparison.Ordinal) ? _user : null);

        public Task<UserEntity?> FindByIdAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(_user is { Id: var id } && id == userId ? _user : null);

        public Task<UserEntity?> FindByExternalLoginAsync(string provider, string subject, CancellationToken ct) =>
            Task.FromResult<UserEntity?>(null);

        public Task UpsertAsync(UserEntity user, CancellationToken ct)
        {
            _user = user;
            return Task.CompletedTask;
        }
    }
}
