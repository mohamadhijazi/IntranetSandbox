using System.Data.Common;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Intranet.Tests.Unit;

public sealed class AuthProviderStoreTests
{
    private static IDbConnectionFactory CreateInMemoryFactory()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"intranet_test_{Guid.NewGuid():N}.db");
        var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        connection.Execute(@"
            CREATE TABLE IF NOT EXISTS AuthProviders (
                Id TEXT NOT NULL PRIMARY KEY,
                PayloadJson TEXT NOT NULL,
                CreatedUtc TEXT NOT NULL
            );
        ");
        return new TestConnectionFactory(connection, dbPath);
    }

    [Fact]
    public async Task Create_and_get_oidc_provider_round_trips()
    {
        var factory = CreateInMemoryFactory();
        var store = new AuthProviderStore(factory);

        var provider = new AuthProviderConfig
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "corp-oidc",
            DisplayName = "Corporate OIDC",
            Type = "Oidc",
            Authority = "https://login.corp.local",
            ClientId = "intranet-client",
            SecretRef = "vault/oidc-secret",
            CallbackPath = "/signin-corp-oidc",
            Enabled = true,
            AutoProvision = false,
            RequireVerifiedEmail = true,
            EmailClaim = "email",
            SubjectClaim = "sub",
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };

        var id = await store.CreateProviderAsync(provider, CancellationToken.None);
        Assert.Equal(provider.Id, id);

        var fetched = await store.GetProviderByIdAsync(provider.Id, CancellationToken.None);
        Assert.NotNull(fetched);
        Assert.Equal("corp-oidc", fetched.Name);
        Assert.Equal("Corporate OIDC", fetched.DisplayName);
        Assert.Equal("Oidc", fetched.Type);
        Assert.True(fetched.Enabled);
    }

    [Fact]
    public async Task Get_provider_by_name_works()
    {
        var factory = CreateInMemoryFactory();
        var store = new AuthProviderStore(factory);

        await store.CreateProviderAsync(new AuthProviderConfig
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "corp-oidc",
            DisplayName = "Corporate OIDC",
            Type = "Oidc",
            Authority = "https://login.corp.local",
            ClientId = "client",
            SecretRef = "ref",
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var byName = await store.GetProviderByNameAsync("CORP-OIDC", CancellationToken.None);
        Assert.NotNull(byName);
        Assert.Equal("corp-oidc", byName.Name);

        var missing = await store.GetProviderByNameAsync("nonexistent", CancellationToken.None);
        Assert.Null(missing);
    }

    [Fact]
    public async Task Get_providers_returns_all()
    {
        var factory = CreateInMemoryFactory();
        var store = new AuthProviderStore(factory);

        await store.CreateProviderAsync(new AuthProviderConfig
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "oidc-1",
            DisplayName = "OIDC 1",
            Type = "Oidc",
            Authority = "https://a.local",
            ClientId = "c1",
            SecretRef = "r1",
            Enabled = true,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);
        await store.CreateProviderAsync(new AuthProviderConfig
        {
            Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Name = "ldap-1",
            DisplayName = "LDAP 1",
            Type = "Ldap",
            Host = "ldap.local",
            UserDnTemplate = "cn={0},dc=local",
            TlsMode = "Ldaps",
            Port = 636,
            Enabled = true,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var providers = await store.GetProvidersAsync(CancellationToken.None);
        Assert.Equal(2, providers.Count);
    }

    [Fact]
    public async Task Update_provider_changes_enabled_state()
    {
        var factory = CreateInMemoryFactory();
        var store = new AuthProviderStore(factory);

        await store.CreateProviderAsync(new AuthProviderConfig
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "test-provider",
            DisplayName = "Test",
            Type = "Oidc",
            Authority = "https://a.local",
            ClientId = "c",
            SecretRef = "r",
            Enabled = true,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var fetched = await store.GetProviderByIdAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"), CancellationToken.None);
        Assert.NotNull(fetched);
        fetched!.Enabled = false;

        var updated = await store.UpdateProviderAsync(fetched, CancellationToken.None);
        Assert.True(updated);

        var verify = await store.GetProviderByIdAsync(fetched.Id, CancellationToken.None);
        Assert.NotNull(verify);
        Assert.False(verify!.Enabled);
    }

    [Fact]
    public async Task Delete_provider_removes_it()
    {
        var factory = CreateInMemoryFactory();
        var store = new AuthProviderStore(factory);

        await store.CreateProviderAsync(new AuthProviderConfig
        {
            Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "test-provider",
            DisplayName = "Test",
            Type = "Oidc",
            Authority = "https://a.local",
            ClientId = "c",
            SecretRef = "r",
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var deleted = await store.DeleteProviderAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"), CancellationToken.None);
        Assert.True(deleted);

        var verify = await store.GetProviderByIdAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"), CancellationToken.None);
        Assert.Null(verify);
    }

    [Fact]
    public async Task Delete_nonexistent_provider_returns_false()
    {
        var factory = CreateInMemoryFactory();
        var store = new AuthProviderStore(factory);

        var deleted = await store.DeleteProviderAsync(Guid.Parse("11111111-1111-1111-1111-111111111111"), CancellationToken.None);
        Assert.False(deleted);
    }

    private sealed class TestConnectionFactory : IDbConnectionFactory
    {
        private readonly SqliteConnection _connection;
        private readonly string _dbPath;

        public TestConnectionFactory(SqliteConnection connection, string dbPath)
        {
            _connection = connection;
            _dbPath = dbPath;
        }

        public DatabaseProvider CoreProvider => DatabaseProvider.Sqlite;

        public Task<DbConnection> CreateCoreConnectionAsync(CancellationToken ct)
        {
            if (_connection.State == System.Data.ConnectionState.Closed)
            {
                _connection.Open();
            }
            return Task.FromResult<DbConnection>(_connection);
        }

        public Task<DbConnection> CreateContentConnectionAsync(Intranet.Domain.Entities.ContentDatabase contentDatabase, CancellationToken ct) =>
            Task.FromResult<DbConnection>(_connection);

        public Task RefreshCredentialCacheAsync(Guid contentDatabaseId, CancellationToken ct) =>
            Task.CompletedTask;
    }
}
