using System.Collections.Concurrent;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class ListSchemaMetadataCache(IListDefinitionStore lists) : IListSchemaMetadataProvider
{
    private readonly ConcurrentDictionary<Guid, ListSchemaMetadata> _schemas = new();

    public async Task<ListSchemaMetadata?> GetAsync(Guid listId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_schemas.TryGetValue(listId, out var schema)) return schema;
        var list = await lists.GetByIdAsync(listId, ct);
        if (list is null) return null;
        var columns = new HashSet<string>(StringComparer.Ordinal) { "Id" };
        foreach (var field in list.Fields.Where(field => field.Type != Intranet.Domain.Enums.FieldType.Computed))
            columns.Add(DynamicListMigrationService.ColumnName(field));
        schema = new ListSchemaMetadata { ListId = list.Id, TableName = list.TableName, Columns = columns };
        _schemas[listId] = schema;
        return schema;
    }

    public void Cache(ListSchemaMetadata metadata) => _schemas[metadata.ListId] = metadata;

    public bool Evict(Guid listId) => _schemas.TryRemove(listId, out _);
}
