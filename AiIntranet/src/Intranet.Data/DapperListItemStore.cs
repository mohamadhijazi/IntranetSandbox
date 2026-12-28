using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class DapperListItemStore(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
    IEnumerable<IDbDialectAdapter> dialects, ISqliteWriteGate gate, IOutboxStore outbox) : IListItemStore
{
    public async Task CreateAsync(ListDefinition list, ListItem item, ListItemVersion version, CancellationToken ct)
    {
        await WriteAsync(list, async (connection, transaction, token) =>
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO ListItems (Id, ListId, CurrentPublishedVersionId, LatestVersionId, PublishStatus, ScheduledPublishUtc, RowVersion, CreatedBy, CreatedUtc, UpdatedUtc) VALUES (@Id, @ListId, @Published, @Latest, @Status, @Scheduled, @RowVersion, @CreatedBy, @CreatedUtc, @UpdatedUtc)",
                HeaderParameters(item), transaction, cancellationToken: token));
            await InsertVersionAsync(connection, transaction, version, token);
            if (list.ContentDatabaseId == Guid.Empty)
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ParentId, @SiteId, @Unique)",
                    new { item.Id, Type = (int)SecurableObjectType.Item, ParentId = list.Id, list.SiteId, Unique = false }, transaction, cancellationToken: token));
            return true;
        }, ct);

        if (list.ContentDatabaseId != Guid.Empty)
        {
            async Task<bool> RegisterAsync(CancellationToken token)
            {
                await using var core = await connections.CreateCoreConnectionAsync(token);
                await core.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ParentId, @SiteId, @Unique)",
                    new { item.Id, Type = (int)SecurableObjectType.Item, ParentId = list.Id, list.SiteId, Unique = false }, cancellationToken: token));
                return true;
            }
            if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(RegisterAsync, ct);
            else await RegisterAsync(ct);
        }
    }

    public async Task<ListItem?> GetHeaderAsync(ListDefinition list, Guid itemId, CancellationToken ct) =>
        await ReadAsync(list, async (connection, token) => await connection.QuerySingleOrDefaultAsync<ListItem>(new CommandDefinition(
            "SELECT Id, ListId, CurrentPublishedVersionId, LatestVersionId, PublishStatus, ScheduledPublishUtc, RowVersion, CreatedBy, CreatedUtc, UpdatedUtc FROM ListItems WHERE Id = @Id AND ListId = @ListId",
            new { Id = itemId, ListId = list.Id }, cancellationToken: token)), ct);

    public async Task<ListItemVersion?> GetVersionAsync(ListDefinition list, Guid versionId, CancellationToken ct) =>
        await ReadAsync(list, async (connection, token) => await connection.QuerySingleOrDefaultAsync<ListItemVersion>(new CommandDefinition(
            "SELECT Id, ListItemId, MajorVersion, MinorVersion, Status, FieldValuesJson, LocaleValuesJson, AuthorId, ReviewerId, ChangeNote, CreatedUtc, PublishedUtc FROM ListItemVersions WHERE Id = @Id",
            new { Id = versionId }, cancellationToken: token)), ct);

    public async Task<IReadOnlyList<ListItemVersion>> GetVersionsAsync(ListDefinition list, Guid itemId, CancellationToken ct) =>
        await ReadAsync(list, async (connection, token) =>
            (await connection.QueryAsync<ListItemVersion>(new CommandDefinition(
                "SELECT Id, ListItemId, MajorVersion, MinorVersion, Status, FieldValuesJson, LocaleValuesJson, AuthorId, ReviewerId, ChangeNote, CreatedUtc, PublishedUtc FROM ListItemVersions WHERE ListItemId = @Id ORDER BY MajorVersion, MinorVersion",
                new { Id = itemId }, cancellationToken: token))).ToArray(), ct);

    public async Task<IReadOnlyList<ListItem>> GetDueScheduledAsync(ListDefinition list, DateTimeOffset nowUtc, CancellationToken ct) =>
        await ReadAsync(list, async (connection, token) =>
            (await connection.QueryAsync<ListItem>(new CommandDefinition(
                "SELECT Id, ListId, CurrentPublishedVersionId, LatestVersionId, PublishStatus, ScheduledPublishUtc, RowVersion, CreatedBy, CreatedUtc, UpdatedUtc FROM ListItems WHERE ListId = @ListId AND PublishStatus = @Status AND ScheduledPublishUtc <= @NowUtc",
                new { ListId = list.Id, Status = (int)ListPublishStatus.Scheduled, NowUtc = nowUtc }, cancellationToken: token))).ToArray(), ct);

    public Task<bool> AddVersionAsync(ListDefinition list, ListItem header, long expectedRowVersion, ListItemVersion version, CancellationToken ct) =>
        WriteAsync(list, async (connection, transaction, token) =>
        {
            await InsertVersionAsync(connection, transaction, version, token);
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE ListItems SET LatestVersionId = @Latest, PublishStatus = @Status, ScheduledPublishUtc = @Scheduled, RowVersion = RowVersion + 1, UpdatedUtc = @UpdatedUtc WHERE Id = @Id AND ListId = @ListId AND RowVersion = @Expected",
                new { Latest = version.Id, Status = (int)version.Status, Scheduled = header.ScheduledPublishUtc, UpdatedUtc = DateTimeOffset.UtcNow,
                    Id = header.Id, ListId = list.Id, Expected = expectedRowVersion }, transaction, cancellationToken: token));
            return changed == 1;
        }, ct);

    public Task<bool> PublishAsync(ListDefinition list, ListItem header, long expectedRowVersion, ListItemVersion publishedVersion, OutboxMessage message, CancellationToken ct) =>
        WriteAsync(list, async (connection, transaction, token) =>
        {
            await InsertVersionAsync(connection, transaction, publishedVersion, token);
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE ListItems SET CurrentPublishedVersionId = @Published, LatestVersionId = @Latest, PublishStatus = @Status, ScheduledPublishUtc = NULL, RowVersion = RowVersion + 1, UpdatedUtc = @UpdatedUtc WHERE Id = @Id AND ListId = @ListId AND RowVersion = @Expected",
                new { Published = publishedVersion.Id, Latest = publishedVersion.Id, Status = (int)ListPublishStatus.Published,
                    UpdatedUtc = DateTimeOffset.UtcNow, Id = header.Id, ListId = list.Id, Expected = expectedRowVersion }, transaction, cancellationToken: token));
            if (changed != 1) return false;
            if (list.TableName.StartsWith("list_", StringComparison.Ordinal))
                await WriteProjectionAsync(connection, transaction, list, header.Id, publishedVersion.FieldValuesJson, token);
            await outbox.AddAsync(connection, transaction, message, token);
            return true;
        }, ct);

    public Task<bool> ScheduleAsync(ListDefinition list, ListItem header, long expectedRowVersion, ListItemVersion scheduledVersion, DateTimeOffset publishAtUtc, CancellationToken ct) =>
        WriteAsync(list, async (connection, transaction, token) =>
        {
            await InsertVersionAsync(connection, transaction, scheduledVersion, token);
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE ListItems SET LatestVersionId = @Latest, PublishStatus = @Status, ScheduledPublishUtc = @PublishAt, RowVersion = RowVersion + 1, UpdatedUtc = @UpdatedUtc WHERE Id = @Id AND ListId = @ListId AND RowVersion = @Expected",
                new { Latest = scheduledVersion.Id, Status = (int)ListPublishStatus.Scheduled, PublishAt = publishAtUtc,
                    UpdatedUtc = DateTimeOffset.UtcNow, Id = header.Id, ListId = list.Id, Expected = expectedRowVersion }, transaction, cancellationToken: token));
            return changed == 1;
        }, ct);

    public Task<bool> ArchiveAsync(ListDefinition list, Guid itemId, CancellationToken ct) =>
        WriteAsync(list, async (connection, transaction, token) =>
        {
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                "UPDATE ListItems SET PublishStatus = @Status, ScheduledPublishUtc = NULL, RowVersion = RowVersion + 1, UpdatedUtc = @UpdatedUtc WHERE Id = @Id AND ListId = @ListId AND PublishStatus <> @Status",
                new { Id = itemId, ListId = list.Id, Status = (int)ListPublishStatus.Archived, UpdatedUtc = DateTimeOffset.UtcNow },
                transaction, cancellationToken: token));
            if (changed == 1 && list.TableName.StartsWith("list_", StringComparison.Ordinal))
            {
                var database = await databases.GetByIdAsync(list.ContentDatabaseId, token) ?? throw new KeyNotFoundException("List content database was not found.");
                var dialect = dialects.Single(item => item.Provider == database.Provider);
                var metadata = new ListSchemaMetadata
                {
                    ListId = list.Id, TableName = list.TableName,
                    Columns = new HashSet<string>(list.Fields.Where(field => field.Type != FieldType.Computed).Select(DynamicListMigrationService.ColumnName).Append("Id"), StringComparer.Ordinal)
                };
                var table = SqlIdentifierValidator.ValidateTableAndQuote(dialect, metadata, list.TableName);
                var idColumn = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, "Id");
                await connection.ExecuteAsync(new CommandDefinition(
                    $"DELETE FROM {table} WHERE {idColumn} = @Id",
                    new { Id = itemId }, transaction, cancellationToken: token));
            }
            return changed == 1;
        }, ct);

    private async Task<T> ReadAsync<T>(ListDefinition list, Func<DbConnection, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(list.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("List content database was not found.");
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        return await read(connection, ct);
    }

    private async Task<T> WriteAsync<T>(ListDefinition list, Func<DbConnection, DbTransaction, CancellationToken, Task<T>> write, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(list.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("List content database was not found.");
        async Task<T> Work(CancellationToken token)
        {
            await using var connection = await connections.CreateContentConnectionAsync(database, token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            var result = await write(connection, transaction, token);
            if (result is bool changed && !changed) { await transaction.RollbackAsync(token); return result; }
            await transaction.CommitAsync(token);
            return result;
        }
        return database.Provider == DatabaseProvider.Sqlite ? await gate.RunAsync(Work, ct) : await Work(ct);
    }

    private static object HeaderParameters(ListItem item) => new
    {
        Id = item.Id, ListId = item.ListId, Published = item.CurrentPublishedVersionId, Latest = item.LatestVersionId,
        Status = (int)item.PublishStatus, Scheduled = item.ScheduledPublishUtc, item.RowVersion, CreatedBy = item.CreatedBy,
        item.CreatedUtc, item.UpdatedUtc
    };

    private static Task<int> InsertVersionAsync(DbConnection connection, DbTransaction transaction, ListItemVersion version, CancellationToken ct) =>
        connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO ListItemVersions (Id, ListItemId, MajorVersion, MinorVersion, Status, FieldValuesJson, LocaleValuesJson, AuthorId, ReviewerId, ChangeNote, CreatedUtc, PublishedUtc) VALUES (@Id, @ListItemId, @MajorVersion, @MinorVersion, @Status, {JsonParameter.Sql(connection, "@FieldValuesJson")}, {JsonParameter.Sql(connection, "@LocaleValuesJson")}, @AuthorId, @ReviewerId, @ChangeNote, @CreatedUtc, @PublishedUtc)",
            new { version.Id, version.ListItemId, version.MajorVersion, version.MinorVersion, Status = (int)version.Status,
                version.FieldValuesJson, version.LocaleValuesJson, version.AuthorId, version.ReviewerId, version.ChangeNote,
                version.CreatedUtc, version.PublishedUtc }, transaction, cancellationToken: ct));

    private async Task WriteProjectionAsync(DbConnection connection, DbTransaction transaction, ListDefinition list,
        Guid itemId, string fieldValuesJson, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(list.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("List content database was not found.");
        var dialect = dialects.Single(item => item.Provider == database.Provider);
        var metadata = new ListSchemaMetadata
        {
            ListId = list.Id, TableName = list.TableName,
            Columns = new HashSet<string>(list.Fields.Where(field => field.Type != FieldType.Computed)
                .Select(DynamicListMigrationService.ColumnName).Append("Id"), StringComparer.Ordinal)
        };
        var table = SqlIdentifierValidator.ValidateTableAndQuote(dialect, metadata, list.TableName);
        using var document = JsonDocument.Parse(fieldValuesJson);
        var idColumn = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, "Id");
        var names = new List<string> { idColumn };
        var parameters = new DynamicParameters();
        parameters.Add("ItemId", itemId);
        var values = new List<string> { "@ItemId" };
        var update = new List<string>();
        var index = 0;
        foreach (var field in list.Fields.Where(field => field.Type != FieldType.Computed))
        {
            var quoted = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, DynamicListMigrationService.ColumnName(field));
            var parameter = "Value" + index++;
            object? value = document.RootElement.TryGetProperty(field.InternalName, out var element) ? field.Type switch
            {
                FieldType.Date or FieldType.DateTime => DateTimeOffset.Parse(element.GetString()!, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal).ToUniversalTime(),
                FieldType.Lookup or FieldType.PeoplePicker or FieldType.GroupPicker => Guid.Parse(element.GetString()!),
                FieldType.JsonBlock or FieldType.MediaReference => element.GetRawText(),
                _ => ToDbValue(element)
            } : null;
            parameters.Add(parameter, value);
            names.Add(quoted);
            var parameterValue = field.Type is FieldType.MultiChoice or FieldType.MultiLookup or FieldType.Taxonomy or FieldType.JsonBlock or FieldType.MediaReference or FieldType.Hyperlink
                ? dialect.Provider == DatabaseProvider.Postgres ? $"CAST(@{parameter} AS JSONB)" : "@" + parameter
                : "@" + parameter;
            values.Add(parameterValue);
            update.Add($"{quoted} = {parameterValue}");
        }
        var exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"SELECT COUNT(1) FROM {table} WHERE {idColumn} = @ItemId", parameters, transaction, cancellationToken: ct));
        if (exists > 0 && update.Count == 0) return;
        var command = exists == 0
            ? $"INSERT INTO {table} ({string.Join(", ", names)}) VALUES ({string.Join(", ", values)})"
            : $"UPDATE {table} SET {string.Join(", ", update)} WHERE {idColumn} = @ItemId";
        await connection.ExecuteAsync(new CommandDefinition(command, parameters, transaction, cancellationToken: ct));
    }

    private static object? ToDbValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.TryGetDecimal(out var number) => number,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Object or JsonValueKind.Array => element.GetRawText(),
        _ => element.ToString()
    };
}
