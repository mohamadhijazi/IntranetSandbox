using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class LibraryStore(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
    ISqliteWriteGate gate, IOutboxStore outbox) : ILibraryStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<LibraryDefinition?> GetByIdAsync(Guid libraryId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Libraries WHERE Id = @Id", new { Id = libraryId }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<LibraryDefinition>(payload, JsonOptions);
    }

    public async Task<IReadOnlyList<LibraryDefinition>> GetBySiteAsync(Guid siteId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Libraries WHERE SiteId = @SiteId", new { SiteId = siteId }, cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<LibraryDefinition>(row, JsonOptions)).OfType<LibraryDefinition>().ToArray();
    }

    public async Task<LibraryDefinition?> GetBySlugAsync(Guid siteId, string slug, CancellationToken ct) =>
        (await GetBySiteAsync(siteId, ct)).FirstOrDefault(library => library.SubsiteId is null && string.Equals(library.Slug, slug, StringComparison.OrdinalIgnoreCase));

    public async Task<LibraryItem?> GetItemAsync(LibraryDefinition library, Guid itemId, CancellationToken ct) =>
        await ReadAsync(library, async connection => await connection.QuerySingleOrDefaultAsync<LibraryItem>(new CommandDefinition(
            "SELECT Id, LibraryId, CurrentPublishedVersionId, LatestVersionId, PublishStatus, RowVersion, CreatedBy, CreatedUtc, UpdatedUtc, HasUniquePermissions, LegalHold FROM LibraryItems WHERE Id = @Id AND LibraryId = @LibraryId",
            new { Id = itemId, LibraryId = library.Id }, cancellationToken: ct)), ct);

    public async Task<LibraryFileVersion?> GetVersionAsync(LibraryDefinition library, Guid versionId, CancellationToken ct) =>
        await ReadAsync(library, async connection => await connection.QuerySingleOrDefaultAsync<LibraryFileVersion>(new CommandDefinition(
            "SELECT Id, LibraryItemId, MajorVersion, MinorVersion, Status, FileName, Extension, NormalizedMimeType, SizeBytes, Sha256, FolderPath, CustomMetadataJson, AuthorId, CreatedUtc, PublishedUtc, ScheduledPublishUtc FROM LibraryFileVersions WHERE Id = @Id",
            new { Id = versionId }, cancellationToken: ct)), ct);

    public async Task<IReadOnlyList<LibraryItem>> GetItemsAsync(LibraryDefinition library, CancellationToken ct) =>
        await ReadAsync(library, async connection => (await connection.QueryAsync<LibraryItem>(new CommandDefinition(
            "SELECT Id, LibraryId, CurrentPublishedVersionId, LatestVersionId, PublishStatus, RowVersion, CreatedBy, CreatedUtc, UpdatedUtc, HasUniquePermissions, LegalHold FROM LibraryItems WHERE LibraryId = @LibraryId AND CurrentPublishedVersionId IS NOT NULL AND PublishStatus <> @Archived",
            new { LibraryId = library.Id, Archived = (int)ListPublishStatus.Archived }, cancellationToken: ct))).ToArray(), ct);

    public async Task<IReadOnlyList<LibraryFileEntry>> GetPublishedFilesAsync(LibraryDefinition library, CancellationToken ct) =>
        await ReadAsync(library, async connection =>
        {
            var results = await connection.QueryAsync<LibraryItem, LibraryFileVersion, LibraryFileEntry>(
                new CommandDefinition(
                    "SELECT i.Id, i.LibraryId, i.CurrentPublishedVersionId, i.LatestVersionId, i.PublishStatus, i.RowVersion, i.CreatedBy, i.CreatedUtc, i.UpdatedUtc, i.HasUniquePermissions, i.LegalHold, v.Id, v.LibraryItemId, v.MajorVersion, v.MinorVersion, v.Status, v.FileName, v.Extension, v.NormalizedMimeType, v.SizeBytes, v.Sha256, v.FolderPath, v.CustomMetadataJson, v.AuthorId, v.CreatedUtc, v.PublishedUtc, v.ScheduledPublishUtc FROM LibraryItems i INNER JOIN LibraryFileVersions v ON v.Id = i.CurrentPublishedVersionId WHERE i.LibraryId = @LibraryId AND i.PublishStatus <> @Archived",
                    new { LibraryId = library.Id, Archived = (int)ListPublishStatus.Archived },
                    cancellationToken: ct),
                (item, version) => new LibraryFileEntry(item, version),
                splitOn: "Id");
            return results.ToArray();
        }, ct);

    public Task ArchiveAsync(LibraryDefinition library, LibraryItem item, CancellationToken ct) =>
        WriteAsync(library, async (connection, transaction, token) =>
        {
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE LibraryItems SET PublishStatus = @Status, RowVersion = RowVersion + 1, UpdatedUtc = @Now WHERE Id = @Id AND RowVersion = @Expected",
                new { Status = (int)ListPublishStatus.Archived, Now = DateTimeOffset.UtcNow, item.Id, Expected = item.RowVersion }, transaction, cancellationToken: token));
            if (changed != 1) throw new InvalidOperationException("Library item changed concurrently.");
        }, ct);

    public async Task<long> GetUsageAsync(LibraryDefinition library, CancellationToken ct) =>
        await ReadAsync(library, async connection => await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COALESCE(SUM(SizeBytes), 0) FROM LibraryFileVersions v INNER JOIN LibraryItems i ON i.Id = v.LibraryItemId WHERE i.LibraryId = @LibraryId",
            new { LibraryId = library.Id }, cancellationToken: ct)), ct);

    public async Task<long> GetItemCountAsync(LibraryDefinition library, CancellationToken ct) =>
        await ReadAsync(library, async connection => await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COUNT(1) FROM LibraryItems WHERE LibraryId = @LibraryId", new { LibraryId = library.Id }, cancellationToken: ct)), ct);

    public async Task<long> GetFileCountAsync(LibraryDefinition library, CancellationToken ct) =>
        await ReadAsync(library, async connection => await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COUNT(1) FROM LibraryItems WHERE LibraryId = @LibraryId", new { LibraryId = library.Id }, cancellationToken: ct)), ct);

    public async Task UpdateAsync(LibraryDefinition library, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            var updated = await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE Libraries SET PayloadJson = {_sql.Payload} WHERE Id = @Id",
                new { library.Id, PayloadJson = JsonSerializer.Serialize(library, JsonOptions) }, cancellationToken: token));
            if (updated != 1) throw new KeyNotFoundException("Library not found.");
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }

    public async Task CreateAsync(LibraryDefinition library, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO Libraries (Id, SiteId, ContentDatabaseId, Slug, PayloadJson, CreatedUtc) VALUES (@Id, @SiteId, @ContentDatabaseId, @Slug, {_sql.Payload}, @CreatedUtc)",
                new { Id = library.Id, SiteId = library.SiteId, ContentDatabaseId = library.ContentDatabaseId, library.Slug,
                    PayloadJson = JsonSerializer.Serialize(library, JsonOptions), library.CreatedUtc }, transaction, cancellationToken: token));
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ParentId, @SiteId, @Unique)",
                new { Id = library.Id, Type = (int)SecurableObjectType.Library, ParentId = library.SubsiteId ?? library.SiteId, SiteId = library.SiteId, Unique = false }, transaction, cancellationToken: token));
            await transaction.CommitAsync(token);
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }

    public async Task SaveUploadAsync(LibraryDefinition library, LibraryItem item, LibraryFileVersion version, CancellationToken ct)
    {
        var newItem = false;
        await WriteAsync(library, async (connection, transaction, token) =>
        {
            var exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(1) FROM LibraryItems WHERE Id = @Id", new { item.Id }, transaction, cancellationToken: token));
            if (exists == 0)
            {
                newItem = true;
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO LibraryItems (Id, LibraryId, CurrentPublishedVersionId, LatestVersionId, PublishStatus, RowVersion, CreatedBy, CreatedUtc, UpdatedUtc, HasUniquePermissions, LegalHold) VALUES (@Id, @LibraryId, NULL, @Latest, @Status, @RowVersion, @CreatedBy, @CreatedUtc, @UpdatedUtc, @Unique, @LegalHold)",
                    new { item.Id, item.LibraryId, Latest = version.Id, Status = (int)item.PublishStatus, item.RowVersion, item.CreatedBy, item.CreatedUtc, item.UpdatedUtc, Unique = item.HasUniquePermissions, item.LegalHold }, transaction, cancellationToken: token));
            }
            else
            {
                var updated = await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE LibraryItems SET LatestVersionId = @Latest, PublishStatus = @Status, RowVersion = RowVersion + 1, UpdatedUtc = @UpdatedUtc WHERE Id = @Id AND RowVersion = @Expected",
                    new { Latest = version.Id, Status = (int)item.PublishStatus, UpdatedUtc = DateTimeOffset.UtcNow, item.Id, Expected = item.RowVersion }, transaction, cancellationToken: token));
                if (updated != 1) throw new InvalidOperationException("Library item changed concurrently.");
            }
            await InsertVersionAsync(connection, transaction, version, token);
        }, ct);
        if (newItem)
        {
            async Task AddSecurable(CancellationToken token)
            {
                await using var connection = await connections.CreateCoreConnectionAsync(token);
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ParentId, @SiteId, @Unique)",
                    new { Id = item.Id, Type = (int)SecurableObjectType.File, ParentId = library.Id, SiteId = library.SiteId, Unique = item.HasUniquePermissions }, cancellationToken: token));
            }
            if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await AddSecurable(token); return true; }, ct);
            else await AddSecurable(ct);
        }
        if (!newItem) item.RowVersion++;
    }

    public async Task PublishAsync(LibraryDefinition library, LibraryItem item, LibraryFileVersion version, OutboxMessage message, CancellationToken ct)
    {
        await WriteAsync(library, async (connection, transaction, token) =>
        {
            var updated = await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE LibraryItems SET CurrentPublishedVersionId = @VersionId, LatestVersionId = @VersionId, PublishStatus = @Status, RowVersion = RowVersion + 1, UpdatedUtc = @UpdatedUtc WHERE Id = @Id AND RowVersion = @Expected",
                new { VersionId = version.Id, Status = (int)ListPublishStatus.Published, UpdatedUtc = DateTimeOffset.UtcNow, item.Id, Expected = item.RowVersion }, transaction, cancellationToken: token));
            if (updated != 1) throw new InvalidOperationException("Library item changed concurrently.");
            await connection.ExecuteAsync(new CommandDefinition("UPDATE LibraryFileVersions SET MajorVersion = @MajorVersion, MinorVersion = 0, Status = @Status, PublishedUtc = @PublishedUtc WHERE Id = @VersionId",
                new { version.MajorVersion, Status = (int)ListPublishStatus.Published, PublishedUtc = DateTimeOffset.UtcNow, VersionId = version.Id }, transaction, cancellationToken: token));
            await outbox.AddAsync(connection, transaction, message, token);
        }, ct);
        item.CurrentPublishedVersionId = version.Id;
        item.LatestVersionId = version.Id;
        item.PublishStatus = ListPublishStatus.Published;
        item.RowVersion++;
        version.Status = ListPublishStatus.Published;
        version.MinorVersion = 0;
        version.PublishedUtc = DateTimeOffset.UtcNow;
    }

    private async Task<T> ReadAsync<T>(LibraryDefinition library, Func<System.Data.Common.DbConnection, Task<T>> read, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(library.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("Library content database not found.");
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        return await read(connection);
    }

    private async Task WriteAsync(LibraryDefinition library, Func<System.Data.Common.DbConnection, System.Data.Common.DbTransaction, CancellationToken, Task> write, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(library.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("Library content database not found.");
        async Task Work(CancellationToken token)
        {
            await using var connection = await connections.CreateContentConnectionAsync(database, token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            await write(connection, transaction, token);
            await transaction.CommitAsync(token);
        }
        if (database.Provider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Work(token); return true; }, ct);
        else await Work(ct);
    }

    private static Task<int> InsertVersionAsync(System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction,
        LibraryFileVersion version, CancellationToken ct) => connection.ExecuteAsync(new CommandDefinition(
        $"INSERT INTO LibraryFileVersions (Id, LibraryItemId, MajorVersion, MinorVersion, Status, FileName, Extension, NormalizedMimeType, SizeBytes, Sha256, FolderPath, CustomMetadataJson, AuthorId, CreatedUtc, PublishedUtc, ScheduledPublishUtc) VALUES (@Id, @LibraryItemId, @MajorVersion, @MinorVersion, @Status, @FileName, @Extension, @NormalizedMimeType, @SizeBytes, @Sha256, @FolderPath, {JsonParameter.Sql(connection, "@CustomMetadataJson")}, @AuthorId, @CreatedUtc, @PublishedUtc, @ScheduledPublishUtc)",
        new { version.Id, version.LibraryItemId, version.MajorVersion, version.MinorVersion, Status = (int)version.Status, version.FileName,
            version.Extension, version.NormalizedMimeType, version.SizeBytes, version.Sha256, version.FolderPath, version.CustomMetadataJson,
            version.AuthorId, version.CreatedUtc, version.PublishedUtc, version.ScheduledPublishUtc }, transaction, cancellationToken: ct));
}
