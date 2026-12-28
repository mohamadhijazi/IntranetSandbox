using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using System.Net;

namespace Intranet.Data;

public sealed class ListItemQueryService(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
    IListDefinitionStore lists, IListSchemaMetadataProvider schemas, IEnumerable<IDbDialectAdapter> dialects,
    IPermissionEvaluator permissions, IServerSideLookupResolver lookups, IComputedFieldEvaluator computedFields) : IListItemQueryService
{
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, JsonElement>>> QueryPublishedAsync(Guid listId, Guid userId,
        IReadOnlyList<ListQueryFilter> filters, IReadOnlyList<ListQuerySort> sorts, int take, int skip, CancellationToken ct)
    {
        var list = await lists.GetByIdAsync(listId, ct) ?? throw new KeyNotFoundException("List not found.");
        if (!await permissions.AuthorizeAsync(userId, list.Id, PermissionMask.ViewPublished, ct))
            throw new UnauthorizedAccessException("The user cannot read this list.");
        var database = await databases.GetByIdAsync(list.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("List content database not found.");
        var metadata = await schemas.GetAsync(list.Id, ct) ?? throw new InvalidOperationException("List schema is not registered.");
        var dialect = dialects.Single(item => item.Provider == database.Provider);
        var command = DapperListQueryBuilder.BuildPublishedPage(dialect, list, metadata, filters, sorts, take, skip, 30, ct);
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        var raw = await connection.QueryAsync(command);
        var result = new List<IReadOnlyDictionary<string, JsonElement>>();
        foreach (var record in raw)
        {
            var row = (IDictionary<string, object>)record;
            if (!row.TryGetValue("Id", out var rawId) || !Guid.TryParse(rawId?.ToString(), out var itemId) ||
                !await permissions.AuthorizeAsync(userId, itemId, PermissionMask.ViewPublished, ct)) continue;
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["Id"] = JsonSerializer.SerializeToElement(itemId) };
            foreach (var field in list.Fields.Where(field => field.Type != FieldType.Computed))
            {
                var column = DynamicListMigrationService.ColumnName(field);
                if (row.TryGetValue(column, out var value) && value is not null)
                {
                    values[field.InternalName] = value switch
                    {
                        string json when field.Type is (FieldType.MultiChoice or FieldType.MultiLookup or FieldType.Taxonomy or FieldType.JsonBlock or FieldType.MediaReference or FieldType.Hyperlink)
                            => JsonSerializer.Deserialize<JsonElement>(json),
                        JsonDocument jsonDocument => jsonDocument.RootElement.Clone(),
                        JsonElement jsonElement => jsonElement.Clone(),
                        _ => JsonSerializer.SerializeToElement(value)
                    };
                }
            }
            foreach (var computed in list.Fields.Where(field => field.Type == FieldType.Computed && !string.IsNullOrWhiteSpace(field.ComputedExpression)))
                values[computed.InternalName] = computedFields.Evaluate(computed.ComputedExpression!, values);
            foreach (var textField in list.Fields.Where(field => field.Type == FieldType.MultiLineText))
                if (values.TryGetValue(textField.InternalName, out var text) && text.ValueKind == JsonValueKind.String)
                    values[textField.InternalName] = JsonSerializer.SerializeToElement(WebUtility.HtmlEncode(text.GetString()));
            if (row.TryGetValue("Id", out var id)) values["Id"] = JsonSerializer.SerializeToElement(id);
            result.Add(values);
        }
        return await lookups.ResolveAsync(list, result, userId, ct);
    }
}
