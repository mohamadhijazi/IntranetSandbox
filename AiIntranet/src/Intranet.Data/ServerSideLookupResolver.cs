using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class ServerSideLookupResolver(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
    IListDefinitionStore lists, ICrossSiteGovernanceService governance, IPermissionEvaluator permissions) : IServerSideLookupResolver
{
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, JsonElement>>> ResolveAsync(ListDefinition sourceList,
        IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> rows, Guid userId, CancellationToken ct)
    {
        var result = rows.Select(row => row.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)).ToArray();
        var lookupFields = sourceList.Fields.Where(field => (field.Type is FieldType.Lookup or FieldType.MultiLookup) && field.TargetListId is not null).ToArray();
        foreach (var targetFields in lookupFields.GroupBy(field => field.TargetListId))
        {
            var targetList = await lists.GetByIdAsync(targetFields.Key!.Value, ct);
            if (targetList is null) { foreach (var field in targetFields) MaskValues(result, field); continue; }
            if (targetFields.Any(field => field.TargetSiteId is { } configuredSite && configuredSite != targetList.SiteId))
            {
                foreach (var field in targetFields) MaskValues(result, field);
                continue;
            }
            var requested = new HashSet<Guid>();
            foreach (var field in targetFields)
                foreach (var row in result)
                    if (row.TryGetValue(field.InternalName, out var value)) AddIds(value, requested);
            if (requested.Count == 0) continue;

            if (sourceList.SiteId != targetList.SiteId && !await governance.AuthorizeAsync(sourceList.SiteId,
                    targetList.SiteId, targetList.Id, CrossSiteAction.Read, userId.ToString("D"), ct))
            {
                foreach (var field in targetFields) MaskValues(result, field);
                continue;
            }
            var readable = await permissions.FilterReadableIdsAsync(userId, targetList.Id, requested.ToArray(), ct);
            if (readable.Count == 0) { foreach (var field in targetFields) MaskValues(result, field); continue; }
            var targetDb = await databases.GetByIdAsync(targetList.ContentDatabaseId, ct);
            if (targetDb is null) { foreach (var field in targetFields) MaskValues(result, field); continue; }
            var values = await ReadPublishedRowsAsync(targetDb, targetList.Id, readable, ct);
            foreach (var field in targetFields)
            {
                foreach (var row in result)
                {
                    if (!row.TryGetValue(field.InternalName, out var json)) continue;
                    if (field.Type == FieldType.Lookup)
                    {
                        if (TryId(json, out var id) && values.TryGetValue(id, out var resolved))
                            row[field.InternalName] = BuildResolved(resolved, field, id);
                        else row[field.InternalName] = JsonSerializer.SerializeToElement<object?>(null);
                    }
                    else if (json.ValueKind == JsonValueKind.Array)
                    {
                        var resolved = json.EnumerateArray().Where(value => TryId(value, out var id) && values.ContainsKey(id))
                            .Select(value => BuildResolved(values[GetId(value)], field, GetId(value))).ToArray();
                        row[field.InternalName] = JsonSerializer.SerializeToElement(resolved);
                    }
                }
            }
        }
        return result;
    }

    private async Task<Dictionary<Guid, JsonElement>> ReadPublishedRowsAsync(ContentDatabase database, Guid listId, IReadOnlySet<Guid> ids, CancellationToken ct)
    {
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        var rows = new List<LookupRow>();
        var predicate = database.Provider == DatabaseProvider.Postgres ? "= ANY(@Ids)" : "IN @Ids";
        foreach (var batch in ids.Chunk(400))
            rows.AddRange(await connection.QueryAsync<LookupRow>(new CommandDefinition(
                $"SELECT v.ListItemId AS Id, v.FieldValuesJson FROM ListItemVersions v INNER JOIN ListItems i ON i.Id = v.ListItemId AND i.CurrentPublishedVersionId = v.Id WHERE i.ListId = @listId AND i.PublishStatus <> {(int)ListPublishStatus.Archived} AND v.ListItemId {predicate}",
                new { listId, Ids = database.Provider == DatabaseProvider.Sqlite ? (object)batch.Select(id => id.ToString("D")).ToArray() : batch }, cancellationToken: ct)));
        return rows.ToDictionary(row => row.Id, row =>
        {
            using var document = JsonDocument.Parse(row.FieldValuesJson);
            return document.RootElement.Clone();
        });
    }

    private static JsonElement BuildResolved(JsonElement source, FieldDefinition definition, Guid itemId)
    {
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var name in JsonSerializer.Deserialize<string[]>(definition.ExtraFieldsJson) ?? [])
            if (source.TryGetProperty(name, out var value)) fields[name] = value.Clone();
        var title = definition.DisplayField is { } display && source.TryGetProperty(display, out var titleElement)
            ? titleElement.Clone() : JsonSerializer.SerializeToElement<object?>(null);
        return JsonSerializer.SerializeToElement(new { id = itemId, title, fields });
    }

    private static void AddIds(JsonElement value, HashSet<Guid> ids)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) if (TryId(item, out var id)) ids.Add(id);
        }
        else if (TryId(value, out var id)) ids.Add(id);
    }
    private static bool TryId(JsonElement value, out Guid id) => Guid.TryParse(value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString(), out id);
    private static Guid GetId(JsonElement value) => Guid.Parse(value.ValueKind == JsonValueKind.String ? value.GetString()! : value.ToString());
    private static void MaskValues(IEnumerable<Dictionary<string, JsonElement>> rows, FieldDefinition field)
    {
        foreach (var row in rows) if (row.ContainsKey(field.InternalName)) row[field.InternalName] = JsonSerializer.SerializeToElement<object?>(null);
    }

    private sealed class LookupRow { public Guid Id { get; set; } public string FieldValuesJson { get; set; } = "{}"; }
}
