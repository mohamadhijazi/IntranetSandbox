using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class SiteCollectionStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : ISiteCollectionStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<SiteCollection>> GetAllAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Sites", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<SiteCollection>(row, JsonOptions)).OfType<SiteCollection>().ToArray();
    }

    public async Task<SiteCollection?> GetBySlugAsync(string slug, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        // Existing Sites rows are serialized site records. Enumerating is intentionally portable across providers.
        var candidates = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Sites", cancellationToken: ct));
        return candidates.Select(Deserialize).FirstOrDefault(site => site is not null && string.Equals(site.Slug, slug, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<SiteCollection?> GetByIdAsync(Guid siteId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Sites WHERE Id = @Id", new { Id = siteId }, cancellationToken: ct));
        return payload is null ? null : Deserialize(payload);
    }

    public async Task UpdateAsync(SiteCollection site, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            var updated = await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE Sites SET PayloadJson = {_sql.Payload} WHERE Id = @Id",
                new { site.Id, PayloadJson = JsonSerializer.Serialize(site, JsonOptions) }, cancellationToken: token));
            if (updated != 1) throw new KeyNotFoundException("Site not found.");
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await writeGate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }

    public Task CreateAsync(SiteCollection site, Guid ownerUserId, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await CreateCoreAsync(site, ownerUserId, token); return true; }, ct)
            : CreateCoreAsync(site, ownerUserId, ct);

    private async Task CreateCoreAsync(SiteCollection site, Guid ownerUserId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var duplicate = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM Sites", transaction: transaction, cancellationToken: ct));
        if (duplicate > 0)
        {
            var existing = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Sites", transaction: transaction, cancellationToken: ct));
            if (existing.Select(Deserialize).Any(candidate => string.Equals(candidate?.Slug, site.Slug, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("A site with that slug already exists.");
        }

        var payload = JsonSerializer.Serialize(site, JsonOptions);
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO Sites (Id, ContentDatabaseId, PayloadJson, CreatedUtc) VALUES (@Id, @ContentDatabaseId, {_sql.Payload}, @CreatedUtc)",
            new { Id = site.Id, ContentDatabaseId = site.ContentDatabaseId, PayloadJson = payload, site.CreatedUtc },
            transaction, cancellationToken: ct));

        var root = new SecurableObject { Id = site.Id, Type = SecurableObjectType.SiteCollection, SiteId = site.Id, HasUniquePermissions = true };
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, NULL, @SiteId, @HasUniquePermissions)",
            new { Id = root.Id, Type = (int)root.Type, SiteId = root.SiteId, root.HasUniquePermissions }, transaction, cancellationToken: ct));

        await SeedAsync(connection, transaction, _sql, site, ownerUserId, ct);
        await transaction.CommitAsync(ct);
    }

    internal static async Task SeedHomeAsync(System.Data.Common.DbConnection connection, DatabaseProvider provider, CancellationToken ct)
    {
        var homeId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var sql = new IdentitySql(provider);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Sites WHERE Id = @Id", new { Id = homeId }, transaction, cancellationToken: ct));
        if (payload is null || Deserialize(payload) is not { } home) return;
        var existing = await connection.QueryAsync<string>(new CommandDefinition(
            $"SELECT PayloadJson FROM {sql.Groups}", transaction: transaction, cancellationToken: ct));
        if (existing.Any(row => JsonSerializer.Deserialize<SecurityGroup>(row, JsonOptions)?.SiteId == homeId)) return;
        await SeedAsync(connection, transaction, sql, home, null, ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task SeedAsync(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        IdentitySql sql, SiteCollection site, Guid? ownerUserId, CancellationToken ct)
    {
        var defaultGroups = new[]
        {
            new SecurityGroup { Id = Guid.NewGuid(), Name = "Read", Type = GroupType.NamedRole, SiteId = site.Id, IsSystemGroup = true },
            new SecurityGroup { Id = Guid.NewGuid(), Name = "Member", Type = GroupType.NamedRole, SiteId = site.Id, IsSystemGroup = true },
            new SecurityGroup { Id = Guid.NewGuid(), Name = "Owner", Type = GroupType.NamedRole, SiteId = site.Id, IsSystemGroup = true },
            new SecurityGroup { Id = Guid.NewGuid(), Name = "Service Super Access", Type = GroupType.NamedRole, SiteId = site.Id, IsSystemGroup = true }
        };
        foreach (var group in defaultGroups)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO {sql.Groups} (Id, PayloadJson, CreatedUtc) VALUES (@Id, {sql.Payload}, @CreatedUtc)",
                new { Id = group.Id, PayloadJson = JsonSerializer.Serialize(group, JsonOptions), CreatedUtc = site.CreatedUtc }, transaction, cancellationToken: ct));
            var mask = PermissionLevels.Profiles[group.Name];
            var permission = new PermissionEntry { Id = Guid.NewGuid(), SecurableObjectId = site.Id,
                PrincipalType = PermissionPrincipalType.Group, PrincipalId = group.Id.ToString("D"), Mask = mask };
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO PermissionEntries (Id, PayloadJson, CreatedUtc) VALUES (@Id, {sql.Payload}, @CreatedUtc)",
                new { Id = permission.Id, PayloadJson = JsonSerializer.Serialize(permission, JsonOptions), CreatedUtc = site.CreatedUtc }, transaction, cancellationToken: ct));
            if (group.Name == "Owner" && ownerUserId is { } owner)
            {
                var membership = new UserGroupMembership { Id = Guid.NewGuid(), UserId = owner, GroupId = group.Id };
                await connection.ExecuteAsync(new CommandDefinition(
                    $"INSERT INTO UserGroups (Id, PayloadJson, CreatedUtc) VALUES (@Id, {sql.Payload}, @CreatedUtc)",
                    new { Id = membership.Id, PayloadJson = JsonSerializer.Serialize(membership, JsonOptions), CreatedUtc = site.CreatedUtc }, transaction, cancellationToken: ct));
            }
        }

        foreach (var skill in new[]
        {
            new SkillDocument { Id = Guid.NewGuid(), Scope = SkillScope.SiteCollection, SiteId = site.Id,
                Kind = SkillKind.Business, FileName = "site-guidance.md", DraftMarkdown = "Use the site's published content and respect its permissions.",
                PublishedMarkdown = "Use the site's published content and respect its permissions.", Status = SkillStatus.Published, UpdatedUtc = site.CreatedUtc },
            new SkillDocument { Id = Guid.NewGuid(), Scope = SkillScope.SiteCollection, SiteId = site.Id,
                Kind = SkillKind.Technical, FileName = "site-technical.md", DraftMarkdown = "Do not expose private content or credentials.",
                PublishedMarkdown = "Do not expose private content or credentials.", Status = SkillStatus.Published, UpdatedUtc = site.CreatedUtc }
        })
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO SkillFiles (Id, PayloadJson, CreatedUtc) VALUES (@Id, {sql.Payload}, @CreatedUtc)",
                new { Id = skill.Id, PayloadJson = JsonSerializer.Serialize(skill, JsonOptions), CreatedUtc = site.CreatedUtc }, transaction, cancellationToken: ct));
        }

    }

    private static SiteCollection? Deserialize(string payload) => JsonSerializer.Deserialize<SiteCollection>(payload, JsonOptions);
}
