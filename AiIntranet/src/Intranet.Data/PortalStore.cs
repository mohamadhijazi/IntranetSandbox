using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class PortalStore(IDbConnectionFactory connections, ISqliteWriteGate gate, IContentDatabaseRegistry databases)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IdentitySql _sql = new(connections.CoreProvider);

    private async Task WriteAsync(Func<DbConnection, DbTransaction, CancellationToken, Task> write, CancellationToken ct)
    {
        async Task<bool> Work(CancellationToken token)
        {
            await using var db = await connections.CreateCoreConnectionAsync(token);
            await using var tx = await db.BeginTransactionAsync(IsolationLevel.Serializable, token);
            await write(db, tx, token);
            await tx.CommitAsync(token);
            return true;
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(Work, ct);
        else await Work(ct);
    }

    private static async Task<T[]> ReadAsync<T>(DbConnection db, string sql, CancellationToken ct, object? args = null, DbTransaction? tx = null)
    {
        var rows = await db.QueryAsync<string>(new CommandDefinition(sql, args, tx, cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<T>(row, Json)).OfType<T>().ToArray();
    }

    public async Task<CmsPage[]> PagesAsync(Guid scopeId, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        return await ReadAsync<CmsPage>(db, "SELECT PayloadJson FROM CmsPages WHERE ScopeId = @scopeId ORDER BY Slug", ct, new { scopeId });
    }

    public Task SavePageAsync(CmsPage page, CancellationToken ct) => WriteAsync(async (db, tx, token) =>
    {
        var revision = page.Versions.Count;
        var args = new { page.Id, page.ScopeId, page.Slug, Revision = revision, Prior = revision - 1, PayloadJson = JsonSerializer.Serialize(page, Json) };
        if (revision == 1)
        {
            await db.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO CmsPages (Id, ScopeId, Slug, Revision, PayloadJson) VALUES (@Id, @ScopeId, @Slug, @Revision, {_sql.Payload})", args, tx, cancellationToken: token));
            await db.ExecuteAsync(new CommandDefinition(
                "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ScopeId, @SiteId, @Unique)",
                new { page.Id, Type = (int)SecurableObjectType.Page, page.ScopeId, page.SiteId, Unique = false }, tx, cancellationToken: token));
        }
        else if (await db.ExecuteAsync(new CommandDefinition(
            $"UPDATE CmsPages SET PayloadJson = {_sql.Payload}, Revision = @Revision WHERE Id = @Id AND Revision = @Prior",
            args, tx, cancellationToken: token)) != 1) throw new InvalidOperationException("Page changed. Reload before saving.");
    }, ct);

    public Task RegisterDatabaseAsync(ContentDatabase database, CancellationToken ct) => WriteAsync(async (db, tx, token) =>
    {
        if (await db.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM ContentDatabases WHERE Name = @Name",
            new { database.Name }, tx, cancellationToken: token)) != 0)
            throw new System.ComponentModel.DataAnnotations.ValidationException("That database name is already in use.");
        await db.ExecuteAsync(new CommandDefinition("""
            INSERT INTO ContentDatabases (Id, Name, Provider, EncryptedConnectionStringRef, MaxCapacityBytes, CurrentUsedBytes, IsDefault, IsActive, CreatedUtc)
            VALUES (@Id, @Name, @Provider, @EncryptedConnectionStringRef, @MaxCapacityBytes, @CurrentUsedBytes, @IsDefault, @IsActive, @CreatedUtc)
            """, database, tx, cancellationToken: token));
    }, ct);

    public Task AddMemberAsync(UserEntity user, CancellationToken ct) => WriteAsync(async (db, tx, token) =>
    {
        var all = await ReadAsync<UserEntity>(db, "SELECT PayloadJson FROM Users", token, tx: tx);
        if (all.Any(existing => existing.NormalizedUserName == user.NormalizedUserName))
            throw new InvalidOperationException("This username is already taken.");
        await db.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO Users (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
            new { user.Id, PayloadJson = JsonSerializer.Serialize(user, Json), user.CreatedUtc }, tx, cancellationToken: token));
    }, ct);

    public async Task<PersonalAccessToken[]> TokensAsync(Guid owner, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        var records = await ReadAsync<PersonalAccessToken>(db, "SELECT PayloadJson FROM PersonalAccessTokens", ct);
        return records.Where(t => t.OwnerUserId == owner.ToString("D") && t.RevokedUtc is null &&
            (t.ExpiresUtc is null || t.ExpiresUtc > DateTimeOffset.UtcNow)).ToArray();
    }

    public Task RevokeTokenAsync(Guid id, Guid owner, CancellationToken ct) => WriteAsync(async (db, tx, token) =>
    {
        var row = (await ReadAsync<PersonalAccessToken>(db, "SELECT PayloadJson FROM PersonalAccessTokens WHERE Id = @id", token, new { id }, tx)).SingleOrDefault();
        if (row is null || row.OwnerUserId != owner.ToString("D")) throw new KeyNotFoundException("Access token not found.");
        row.RevokedUtc = DateTimeOffset.UtcNow;
        await db.ExecuteAsync(new CommandDefinition($"UPDATE PersonalAccessTokens SET PayloadJson = {_sql.Payload} WHERE Id = @id",
            new { id, PayloadJson = JsonSerializer.Serialize(row, Json) }, tx, cancellationToken: token));
    }, ct);

    public async Task<UserEntity[]> UsersAsync(CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        return await ReadAsync<UserEntity>(db, "SELECT PayloadJson FROM Users", ct);
    }

    public async Task<UserGroupMembership[]> MembershipsAsync(CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        return await ReadAsync<UserGroupMembership>(db, "SELECT PayloadJson FROM UserGroups", ct);
    }

    public Task SetMemberAsync(Guid groupId, Guid userId, bool add, CancellationToken ct) =>
        WriteAsync(async (db, tx, token) =>
        {
            var members = await ReadAsync<UserGroupMembership>(db, "SELECT PayloadJson FROM UserGroups", token, tx: tx);
            var current = members.FirstOrDefault(m => m.UserId == userId && m.GroupId == groupId);
            if (current is null && add)
            {
                var member = new UserGroupMembership { Id = Guid.NewGuid(), UserId = userId, GroupId = groupId };
                await db.ExecuteAsync(new CommandDefinition(
                    $"INSERT INTO UserGroups (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
                    new { member.Id, PayloadJson = JsonSerializer.Serialize(member, Json), CreatedUtc = DateTimeOffset.UtcNow }, tx, cancellationToken: token));
            }
            if (current is not null && !add)
                await db.ExecuteAsync(new CommandDefinition("DELETE FROM UserGroups WHERE Id = @Id", new { current.Id }, tx, cancellationToken: token));
        }, ct);

    public Task ReplacePermissionsAsync(SecurableObject resource, bool inherit, IReadOnlyList<PermissionEntry> entries, CancellationToken ct) =>
        WriteAsync(async (db, tx, token) =>
        {
            if (inherit && resource.ParentId is null) throw new ArgumentException("A site collection must have its own permissions.");
            var existing = await ReadAsync<PermissionEntry>(db, "SELECT PayloadJson FROM PermissionEntries", token, tx: tx);
            foreach (var old in existing.Where(e => e.SecurableObjectId == resource.Id))
                await db.ExecuteAsync(new CommandDefinition("DELETE FROM PermissionEntries WHERE Id = @Id", new { old.Id }, tx, cancellationToken: token));
            if (!inherit)
                foreach (var entry in entries)
                    await db.ExecuteAsync(new CommandDefinition(
                        $"INSERT INTO PermissionEntries (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
                        new { entry.Id, PayloadJson = JsonSerializer.Serialize(entry, Json), CreatedUtc = DateTimeOffset.UtcNow }, tx, cancellationToken: token));
            await db.ExecuteAsync(new CommandDefinition("UPDATE SecurableObjects SET HasUniquePermissions = @Unique WHERE Id = @Id",
                new { resource.Id, Unique = !inherit }, tx, cancellationToken: token));
        }, ct);

    public async Task<T?> SettingAsync<T>(string key, CancellationToken ct) where T : class
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        return (await ReadAsync<T>(db, "SELECT PayloadJson FROM AdminSettings WHERE SettingKey = @key", ct, new { key })).SingleOrDefault();
    }

    public Task SaveSettingAsync<T>(string key, T value, CancellationToken ct) => WriteAsync(async (db, tx, token) =>
    {
        var args = new { key, PayloadJson = JsonSerializer.Serialize(value, Json) };
        await db.ExecuteAsync(new CommandDefinition("DELETE FROM AdminSettings WHERE SettingKey = @key", args, tx, cancellationToken: token));
        await db.ExecuteAsync(new CommandDefinition($"INSERT INTO AdminSettings (SettingKey, PayloadJson) VALUES (@key, {_sql.Payload})",
            args, tx, cancellationToken: token));
    }, ct);

    public async Task<string[]> FoldersAsync(Guid libraryId, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        return (await db.QueryAsync<string>(new CommandDefinition("SELECT FolderPath FROM LibraryFolders WHERE LibraryId = @libraryId",
            new { libraryId }, cancellationToken: ct))).ToArray();
    }

    public Task SetFolderAsync(Guid libraryId, string path, bool create, CancellationToken ct) => WriteAsync(async (db, tx, token) =>
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        var sql = create ? "INSERT INTO LibraryFolders (LibraryId, FolderKey, FolderPath) VALUES (@libraryId, @key, @path)"
            : "DELETE FROM LibraryFolders WHERE LibraryId = @libraryId AND FolderKey = @key";
        await db.ExecuteAsync(new CommandDefinition(sql, new { libraryId, key, path }, tx, cancellationToken: token));
    }, ct);

    private async Task<DbConnection> ContentAsync(Guid databaseId, CancellationToken ct) =>
        await connections.CreateContentConnectionAsync(await databases.GetByIdAsync(databaseId, ct)
            ?? throw new KeyNotFoundException("The content database is unavailable."), ct);

    public async Task<ListItemVersion[]> ItemsAsync(ListDefinition list, bool preview, CancellationToken ct)
    {
        await using var db = await ContentAsync(list.ContentDatabaseId, ct);
        var pointer = preview ? "LatestVersionId" : "CurrentPublishedVersionId";
        var rows = await db.QueryAsync<ListItemVersion>(new CommandDefinition(
            $"SELECT v.* FROM ListItems i JOIN ListItemVersions v ON v.Id = i.{pointer} AND i.Id = v.ListItemId WHERE i.ListId = @Id AND i.PublishStatus <> @Archived ORDER BY v.CreatedUtc DESC, i.Id",
            new { list.Id, Archived = (int)ListPublishStatus.Archived }, cancellationToken: ct));
        return rows.ToArray();
    }

    public async Task<LibraryFileVersion[]> FilesAsync(LibraryDefinition library, bool preview, CancellationToken ct)
    {
        await using var db = await ContentAsync(library.ContentDatabaseId, ct);
        var pointer = preview ? "LatestVersionId" : "CurrentPublishedVersionId";
        var rows = await db.QueryAsync<LibraryFileVersion>(new CommandDefinition(
            $"SELECT v.* FROM LibraryItems i JOIN LibraryFileVersions v ON v.Id = i.{pointer} AND i.Id = v.LibraryItemId WHERE i.LibraryId = @Id AND i.PublishStatus <> @Archived ORDER BY v.CreatedUtc DESC, i.Id",
            new { library.Id, Archived = (int)ListPublishStatus.Archived }, cancellationToken: ct));
        return rows.ToArray();
    }
}
