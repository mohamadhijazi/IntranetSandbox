using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class FieldReferenceValidator(IUserAccountStore users, ISecurityGroupStore groups,
    IListDefinitionStore lists, IServerSideLookupResolver lookups, ILibraryStore libraries, IPermissionEvaluator permissions) : IFieldReferenceValidator
{
    public async Task<bool> IsValidReferenceAsync(FieldDefinition definition, JsonElement value, Guid siteId, Guid userId, CancellationToken ct)
    {
        if (definition.Type is FieldType.Lookup or FieldType.MultiLookup)
        {
            if (definition.ListId is not { } sourceListId || definition.TargetListId is null) return false;
            var source = await lists.GetByIdAsync(sourceListId, ct);
            if (source is null && await libraries.GetByIdAsync(sourceListId, ct) is { } library)
                source = new ListDefinition { Id = library.Id, SiteId = library.SiteId, ContentDatabaseId = library.ContentDatabaseId,
                    Name = library.Name, Fields = library.Fields, TableName = "" };
            if (source is null || source.SiteId != siteId ||
                (definition.Type == FieldType.MultiLookup ? value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 100 :
                    value.ValueKind != JsonValueKind.String)) return false;
            var row = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [definition.InternalName] = value.Clone() };
            var resolved = await lookups.ResolveAsync(source, [row], userId, ct);
            if (!resolved[0].TryGetValue(definition.InternalName, out var valueOut) || valueOut.ValueKind == JsonValueKind.Null) return false;
            return definition.Type != FieldType.MultiLookup || valueOut.ValueKind == JsonValueKind.Array && valueOut.GetArrayLength() == value.GetArrayLength();
        }

        if (definition.Type == FieldType.MediaReference)
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("libraryId", out var libraryKey) ||
                !value.TryGetProperty("itemId", out var itemKey) || !Guid.TryParse(libraryKey.ToString(), out var libraryId) ||
                !Guid.TryParse(itemKey.ToString(), out var itemId)) return false;
            var library = await libraries.GetByIdAsync(libraryId, ct);
            return library?.SiteId == siteId && await permissions.AuthorizeAsync(userId, library.Id, PermissionMask.ViewPublished, ct) &&
                await permissions.AuthorizeAsync(userId, itemId, PermissionMask.ViewPublished, ct) &&
                await libraries.GetItemAsync(library, itemId, ct) is { CurrentPublishedVersionId: not null, PublishStatus: not ListPublishStatus.Archived };
        }
        if (value.ValueKind != JsonValueKind.String) return false;
        if (definition.Type == FieldType.PeoplePicker)
        {
            var ids = ReadIds(value);
            if (ids.Count is < 1 or > 100) return false;
            foreach (var id in ids)
            {
                var user = await users.FindByIdAsync(id, ct);
                if (user is not { IsActive: true }) return false;
            }
            return true;
        }

        if (definition.Type == FieldType.GroupPicker)
        {
            var ids = ReadIds(value);
            if (ids.Count is < 1 or > 100) return false;
            foreach (var id in ids)
            {
                var group = await groups.GetGroupByIdAsync(id, ct);
                if (group is null || group.SiteId is not null && group.SiteId != siteId) return false;
            }
            return true;
        }

        return false;
    }

    private static IReadOnlyList<Guid> ReadIds(JsonElement value)
    {
        var values = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToArray() : [value];
        return values.Select(item => Guid.TryParse(item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString(), out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).Distinct().ToArray();
    }
}
