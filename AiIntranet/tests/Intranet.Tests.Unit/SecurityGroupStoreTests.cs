using System.Data.Common;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Intranet.Tests.Unit;

public sealed class SecurityGroupStoreTests
{
    private static IDbConnectionFactory CreateInMemoryFactory()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"intranet_test_{Guid.NewGuid():N}.db");
        var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        connection.Execute(@"
            CREATE TABLE IF NOT EXISTS Groups (
                Id TEXT NOT NULL PRIMARY KEY,
                PayloadJson TEXT NOT NULL,
                CreatedUtc TEXT NOT NULL
            );
        ");
        return new TestConnectionFactory(connection, dbPath);
    }

    [Fact]
    public async Task Create_and_get_department_round_trips()
    {
        var factory = CreateInMemoryFactory();
        var store = new SecurityGroupStore(factory);

        var dept = new SecurityGroup
        {
            Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
            Name = "Engineering",
            Type = GroupType.OrgUnit,
            SiteId = null,
            IsSystemGroup = false,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };

        var id = await store.CreateGroupAsync(dept, CancellationToken.None);
        Assert.Equal(dept.Id, id);

        var fetched = await store.GetGroupByIdAsync(dept.Id, CancellationToken.None);
        Assert.NotNull(fetched);
        Assert.Equal("Engineering", fetched.Name);
        Assert.Equal(GroupType.OrgUnit, fetched.Type);
        Assert.False(fetched.IsSystemGroup);
    }

    [Fact]
    public async Task Get_groups_returns_all_departments()
    {
        var factory = CreateInMemoryFactory();
        var store = new SecurityGroupStore(factory);

        await store.CreateGroupAsync(new SecurityGroup
        {
            Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
            Name = "Engineering",
            Type = GroupType.OrgUnit,
            IsSystemGroup = false,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);
        await store.CreateGroupAsync(new SecurityGroup
        {
            Id = Guid.Parse("44444444-4444-4444-4444-444444444444"),
            Name = "HR",
            Type = GroupType.OrgUnit,
            IsSystemGroup = false,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var groups = await store.GetGroupsAsync(CancellationToken.None);
        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.Name == "Engineering");
        Assert.Contains(groups, g => g.Name == "HR");
    }

    [Fact]
    public async Task Update_department_changes_name()
    {
        var factory = CreateInMemoryFactory();
        var store = new SecurityGroupStore(factory);

        await store.CreateGroupAsync(new SecurityGroup
        {
            Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
            Name = "Engineering",
            Type = GroupType.OrgUnit,
            IsSystemGroup = false,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var fetched = await store.GetGroupByIdAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), CancellationToken.None);
        Assert.NotNull(fetched);
        fetched!.Name = "Engineering & Platform";

        var updated = await store.UpdateGroupAsync(fetched, CancellationToken.None);
        Assert.True(updated);

        var verify = await store.GetGroupByIdAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), CancellationToken.None);
        Assert.NotNull(verify);
        Assert.Equal("Engineering & Platform", verify!.Name);
    }

    [Fact]
    public async Task Delete_department_removes_it()
    {
        var factory = CreateInMemoryFactory();
        var store = new SecurityGroupStore(factory);

        await store.CreateGroupAsync(new SecurityGroup
        {
            Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
            Name = "Engineering",
            Type = GroupType.OrgUnit,
            IsSystemGroup = false,
            CreatedUtc = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        }, CancellationToken.None);

        var deleted = await store.DeleteGroupAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), CancellationToken.None);
        Assert.True(deleted);

        var verify = await store.GetGroupByIdAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), CancellationToken.None);
        Assert.Null(verify);
    }

    [Fact]
    public async Task Delete_nonexistent_department_returns_false()
    {
        var factory = CreateInMemoryFactory();
        var store = new SecurityGroupStore(factory);

        var deleted = await store.DeleteGroupAsync(Guid.Parse("33333333-3333-3333-3333-333333333333"), CancellationToken.None);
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
