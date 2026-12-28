using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Intranet.Data.Abstractions;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class ListDefinitionStore(IDbConnectionFactory connections, ISqliteWriteGate gate,
    IContentDatabaseRegistry databases, IEnumerable<IDbDialectAdapter> dialects) : IListDefinitionStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new LegacyFieldTypeJsonConverter());
        return options;
    }

    private static string NormalizeLegacyListPayload(string payload)
    {
        var node = JsonNode.Parse(payload)?.AsObject();
        if (node is null) return payload;

        var listIdText = node["id"]?.GetValue<string>();
        if (Guid.TryParse(listIdText, out var listId) &&
            node["fields"] is JsonArray fields)
        {
            foreach (var fieldNode in fields.OfType<JsonObject>())
            {
                if (fieldNode["id"] is null)
                {
                    var internalName = fieldNode["internalName"]?.GetValue<string>() ?? string.Empty;
                    var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{listId:D}:{internalName}"));
                    fieldNode["id"] = new Guid(digest.AsSpan(0, 16)).ToString("D");
                }
                if (fieldNode["listId"] is null)
                    fieldNode["listId"] = listId;
                if (string.Equals(fieldNode["type"]?.ToString(), "Text", StringComparison.OrdinalIgnoreCase))
                    fieldNode["type"] = FieldType.SingleLineText.ToString();
            }
        }
        if (string.IsNullOrWhiteSpace(node["slug"]?.ToString()))
        {
            var slug = System.Text.RegularExpressions.Regex.Replace(node["name"]?.ToString().ToLowerInvariant() ?? "", "[^a-z0-9]+", "-").Trim('-');
            node["slug"] = slug.Length == 0 ? listIdText : slug;
        }
        return node.ToJsonString(JsonOptions);
    }
    public async Task<ListDefinition?> GetByIdAsync(Guid listId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Lists WHERE Id = @Id", new { Id = listId }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<ListDefinition>(NormalizeLegacyListPayload(payload), JsonOptions);
    }
    public async Task<IReadOnlyList<ListDefinition>> GetBySiteAsync(Guid siteId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Lists WHERE SiteId = @SiteId", new { SiteId = siteId }, cancellationToken: ct));
        return payloads.Select(payload => JsonSerializer.Deserialize<ListDefinition>(NormalizeLegacyListPayload(payload), JsonOptions)).OfType<ListDefinition>().ToArray();
    }
    public async Task<IReadOnlyList<ListDefinition>> GetAllAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Lists", cancellationToken: ct));
        return payloads.Select(payload => JsonSerializer.Deserialize<ListDefinition>(NormalizeLegacyListPayload(payload), JsonOptions)).OfType<ListDefinition>().ToArray();
    }
    public async Task UpdateAsync(ListDefinition list, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token);
            var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
                "SELECT PayloadJson FROM Lists WHERE Id = @Id", new { list.Id }, tx, cancellationToken: token))
                ?? throw new KeyNotFoundException("List not found.");
            var prior = JsonSerializer.Deserialize<ListDefinition>(NormalizeLegacyListPayload(payload), JsonOptions)!;
            if (prior.SchemaVersion != list.SchemaVersion) throw new InvalidOperationException("List settings changed. Reload before saving.");
            list.SchemaVersion++;
            var updated = await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE Lists SET Name = @Name, PayloadJson = {_sql.Payload} WHERE Id = @Id",
                new { list.Id, list.Name, PayloadJson = JsonSerializer.Serialize(list, JsonOptions) }, tx, cancellationToken: token));
            if (updated != 1) throw new KeyNotFoundException("List not found.");
            if (!prior.Fields.SequenceEqual(list.Fields))
            {
                var database = await databases.GetByIdAsync(list.ContentDatabaseId, token)
                    ?? throw new KeyNotFoundException("Content database not found.");
                if (!database.IsActive) throw new InvalidOperationException("Content database is inactive.");
                var dialect = dialects.Single(d => d.Provider == database.Provider);
                await connection.ExecuteAsync(new CommandDefinition("DELETE FROM ListFieldDefinitions WHERE ListId = @Id",
                    new { list.Id }, tx, cancellationToken: token));
                foreach (var field in list.Fields)
                    await connection.ExecuteAsync(new CommandDefinition(
                        $"INSERT INTO ListFieldDefinitions (Id, ListId, InternalName, FieldType, PayloadJson, CreatedUtc) VALUES (@Id, @ListId, @InternalName, @FieldType, {_sql.Payload}, @CreatedUtc)",
                        new { field.Id, ListId = list.Id, field.InternalName, FieldType = (int)field.Type,
                            PayloadJson = JsonSerializer.Serialize(field, JsonOptions), list.CreatedUtc }, tx, cancellationToken: token));
                if (database.IsDefault && database.Provider != DatabaseProvider.MySql)
                    await DynamicListMigrationService.AlterAsync(connection, tx, dialect, prior, list, token);
                else
                {
                    await using var content = await connections.CreateContentConnectionAsync(database, token);
                    if (database.Provider == DatabaseProvider.MySql)
                        await DynamicListMigrationService.AlterAsync(content, null, dialect, prior, list, token);
                    else
                    {
                        await using var migration = await content.BeginTransactionAsync(token);
                        await DynamicListMigrationService.AlterAsync(content, migration, dialect, prior, list, token);
                        await migration.CommitAsync(token);
                    }
                }
            }
            await tx.CommitAsync(token);
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }

    public async Task SaveAsync(ListDefinition list, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(token);
            var id = list.Id;
            var payload = JsonSerializer.Serialize(list, JsonOptions);
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO Lists (Id, SiteId, ContentDatabaseId, Name, TableName, PayloadJson, CreatedUtc) VALUES (@Id, @SiteId, @ContentDatabaseId, @Name, @TableName, {_sql.Payload}, @CreatedUtc)",
                new { Id = id, SiteId = list.SiteId, ContentDatabaseId = list.ContentDatabaseId, list.Name, list.TableName, PayloadJson = payload, list.CreatedUtc }, transaction, cancellationToken: token));
            foreach (var field in list.Fields)
                await connection.ExecuteAsync(new CommandDefinition(
                    $"INSERT INTO ListFieldDefinitions (Id, ListId, InternalName, FieldType, PayloadJson, CreatedUtc) VALUES (@Id, @ListId, @InternalName, @FieldType, {_sql.Payload}, @CreatedUtc)",
                    new { Id = field.Id, ListId = id, field.InternalName, FieldType = (int)field.Type, PayloadJson = JsonSerializer.Serialize(field, JsonOptions), CreatedUtc = list.CreatedUtc }, transaction, cancellationToken: token));
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ParentId, @SiteId, @Unique)",
                new { Id = id, Type = (int)SecurableObjectType.List, ParentId = list.SubsiteId ?? list.SiteId, SiteId = list.SiteId, Unique = false }, transaction, cancellationToken: token));
            await transaction.CommitAsync(token);
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }
}

internal sealed class LegacyFieldTypeJsonConverter : JsonConverter<FieldType>
{
    public override FieldType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var value = reader.GetString();
            if (string.Equals(value, "Text", StringComparison.OrdinalIgnoreCase))
                return FieldType.SingleLineText;
            if (Enum.TryParse<FieldType>(value, ignoreCase: true, out var parsed))
                return parsed;
        }
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var numeric) &&
            Enum.IsDefined(typeof(FieldType), numeric))
        {
            return (FieldType)numeric;
        }
        throw new JsonException($"Invalid FieldType value.");
    }

    public override void Write(Utf8JsonWriter writer, FieldType value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
