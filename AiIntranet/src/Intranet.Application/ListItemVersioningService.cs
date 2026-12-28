using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application;

public sealed class ListItemVersioningService(
    IListDefinitionStore lists,
    IListItemStore items,
    IPermissionEvaluator permissions,
    IFieldTypeValidationService fieldValidation,
    IFieldUniquenessValidator uniqueness,
    ISearchIndexAdapter searchIndex) : IListItemVersioningService
{
    public async Task<ListVersionSnapshot> CreateDraftAsync(Guid listId, Guid authorId, string fieldValuesJson,
        string localeValuesJson, string? changeNote, CancellationToken ct)
    {
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(authorId, list.Id, PermissionMask.Create, ct);
        var values = await ValidateFieldsAsync(list, fieldValuesJson, authorId, null, ct);
        var itemId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var version = new ListItemVersion
        {
            Id = Guid.NewGuid(), ListItemId = itemId, MajorVersion = 0, MinorVersion = 1,
            Status = ListPublishStatus.Draft, FieldValuesJson = JsonSerializer.Serialize(values),
            LocaleValuesJson = localeValuesJson, AuthorId = authorId, ChangeNote = changeNote, CreatedUtc = now
        };
        var header = new ListItem { Id = itemId, ListId = list.Id, LatestVersionId = version.Id,
            PublishStatus = ListPublishStatus.Draft, RowVersion = 1, CreatedBy = authorId, CreatedUtc = now, UpdatedUtc = now };
        await items.CreateAsync(list, header, version, ct);
        return new(header, version);
    }

    public async Task<ListVersionSnapshot> EditDraftAsync(Guid listId, Guid itemId, Guid authorId, string fieldValuesJson,
        string localeValuesJson, string? changeNote, CancellationToken ct, Guid? expectedVersionId = null)
    {
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(authorId, list.Id, PermissionMask.Edit, ct);
        await EnsurePermissionAsync(authorId, itemId, PermissionMask.Edit, ct);
        var header = await GetHeaderAsync(list, itemId, ct);
        if (expectedVersionId.HasValue && header.LatestVersionId != expectedVersionId)
            throw new InvalidOperationException("List item changed concurrently.");
        var latest = await GetVersionAsync(list, header.LatestVersionId, ct);
        if (header.PublishStatus == ListPublishStatus.Archived) throw new InvalidOperationException("Archived items cannot be edited.");
        var values = await ValidateFieldsAsync(list, fieldValuesJson, authorId, itemId, ct);
        var versions = await items.GetVersionsAsync(list, itemId, ct);
        var currentMajor = header.CurrentPublishedVersionId is { } publishedId
            ? (await GetVersionAsync(list, publishedId, ct)).MajorVersion
            : latest.MajorVersion;
        var minor = versions.Where(version => version.MajorVersion == currentMajor).Select(version => version.MinorVersion).DefaultIfEmpty(0).Max() + 1;
        var version = new ListItemVersion
        {
            Id = Guid.NewGuid(), ListItemId = itemId, MajorVersion = currentMajor, MinorVersion = minor,
            Status = ListPublishStatus.Draft, FieldValuesJson = JsonSerializer.Serialize(values), LocaleValuesJson = localeValuesJson,
            AuthorId = authorId, ChangeNote = changeNote, CreatedUtc = DateTimeOffset.UtcNow
        };
        if (!await items.AddVersionAsync(list, header, header.RowVersion, version, ct)) throw new InvalidOperationException("List item changed concurrently.");
        header.LatestVersionId = version.Id; header.PublishStatus = ListPublishStatus.Draft; header.RowVersion++;
        return new(header, version);
    }

    public async Task<ListVersionSnapshot> SubmitForReviewAsync(Guid listId, Guid itemId, Guid reviewerId, CancellationToken ct)
    {
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(reviewerId, list.Id, PermissionMask.Edit, ct);
        await EnsurePermissionAsync(reviewerId, itemId, PermissionMask.Edit, ct);
        var header = await GetHeaderAsync(list, itemId, ct);
        var draft = await GetVersionAsync(list, header.LatestVersionId, ct);
        if (draft.Status != ListPublishStatus.Draft) throw new InvalidOperationException("Only a draft version can be submitted for review.");
        var version = Clone(draft, ListPublishStatus.InReview, reviewerId, draft.MajorVersion,
            (await items.GetVersionsAsync(list, itemId, ct)).Where(item => item.MajorVersion == draft.MajorVersion).Max(item => item.MinorVersion) + 1);
        version.ReviewerId = reviewerId;
        if (!await items.AddVersionAsync(list, header, header.RowVersion, version, ct)) throw new InvalidOperationException("List item changed concurrently.");
        header.LatestVersionId = version.Id; header.PublishStatus = ListPublishStatus.InReview; header.RowVersion++;
        return new(header, version);
    }

    public async Task<ListVersionSnapshot> PublishAsync(Guid listId, Guid itemId, Guid actorId, string correlationId, CancellationToken ct)
    {
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(actorId, list.Id, PermissionMask.ApprovePublish, ct);
        await EnsurePermissionAsync(actorId, itemId, PermissionMask.ApprovePublish, ct);
        var header = await GetHeaderAsync(list, itemId, ct);
        var draft = await GetVersionAsync(list, header.LatestVersionId, ct);
        if (draft.Status is not (ListPublishStatus.Draft or ListPublishStatus.InReview or ListPublishStatus.Scheduled))
            throw new InvalidOperationException("Only a draft or reviewed version can be published.");
        var priorMajor = header.CurrentPublishedVersionId is { } currentId ? (await GetVersionAsync(list, currentId, ct)).MajorVersion : 0;
        var published = Clone(draft, ListPublishStatus.Published, actorId, priorMajor + 1, 0);
        published.PublishedUtc = DateTimeOffset.UtcNow;
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(), EventType = "content.published", AggregateId = itemId.ToString("D"), SiteId = list.SiteId,
            PayloadJson = JsonSerializer.Serialize(new { listId, itemId, versionId = published.Id }),
            CorrelationId = correlationId, Status = "Pending", CreatedUtc = DateTimeOffset.UtcNow
        };
        if (!await items.PublishAsync(list, header, header.RowVersion, published, message, ct)) throw new InvalidOperationException("List item changed concurrently.");
        header.CurrentPublishedVersionId = published.Id; header.LatestVersionId = published.Id; header.PublishStatus = ListPublishStatus.Published;
        header.ScheduledPublishUtc = null; header.RowVersion++;
        await IndexPublishedAsync(list, header, published, ct);
        return new(header, published);
    }

    public async Task<ListVersionSnapshot> ScheduleAsync(Guid listId, Guid itemId, Guid actorId, DateTimeOffset publishAtUtc, CancellationToken ct)
    {
        if (publishAtUtc <= DateTimeOffset.UtcNow) throw new ArgumentException("Scheduled publish time must be in the future.");
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(actorId, list.Id, PermissionMask.ApprovePublish, ct);
        await EnsurePermissionAsync(actorId, itemId, PermissionMask.ApprovePublish, ct);
        var header = await GetHeaderAsync(list, itemId, ct);
        var draft = await GetVersionAsync(list, header.LatestVersionId, ct);
        if (draft.Status is not (ListPublishStatus.Draft or ListPublishStatus.InReview)) throw new InvalidOperationException("Only draft or in-review items can be scheduled.");
        var version = Clone(draft, ListPublishStatus.Scheduled, actorId, draft.MajorVersion, draft.MinorVersion + 1);
        if (!await items.ScheduleAsync(list, header, header.RowVersion, version, publishAtUtc, ct)) throw new InvalidOperationException("List item changed concurrently.");
        header.LatestVersionId = version.Id; header.PublishStatus = ListPublishStatus.Scheduled;
        header.ScheduledPublishUtc = publishAtUtc; header.RowVersion++;
        return new(header, version);
    }

    public async Task<ListVersionSnapshot> GetVisibleAsync(Guid listId, Guid itemId, Guid userId, bool preview, CancellationToken ct)
    {
        var list = await GetListAsync(listId, ct);
        var header = await GetHeaderAsync(list, itemId, ct);
        if (preview)
        {
            await EnsurePermissionAsync(userId, list.Id, PermissionMask.ViewDraftPreview, ct);
            await EnsurePermissionAsync(userId, itemId, PermissionMask.ViewDraftPreview, ct);
            return new(header, await GetVersionAsync(list, header.LatestVersionId, ct));
        }
        await EnsurePermissionAsync(userId, list.Id, PermissionMask.ViewPublished, ct);
        await EnsurePermissionAsync(userId, itemId, PermissionMask.ViewPublished, ct);
        if (header.CurrentPublishedVersionId is not { } publishedId) throw new KeyNotFoundException("No published version exists.");
        return new(header, await GetVersionAsync(list, publishedId, ct));
    }

    public async Task<JsonElement> CompareAsync(Guid listId, Guid itemId, Guid firstVersionId, Guid secondVersionId, Guid userId, CancellationToken ct)
    {
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(userId, list.Id, PermissionMask.ViewDraftPreview, ct);
        await EnsurePermissionAsync(userId, itemId, PermissionMask.ViewDraftPreview, ct);
        var versions = await items.GetVersionsAsync(list, itemId, ct);
        var firstVersion = versions.FirstOrDefault(version => version.Id == firstVersionId) ?? throw new KeyNotFoundException("List item version not found.");
        var secondVersion = versions.FirstOrDefault(version => version.Id == secondVersionId) ?? throw new KeyNotFoundException("List item version not found.");
        using var first = JsonDocument.Parse(firstVersion.FieldValuesJson);
        using var second = JsonDocument.Parse(secondVersion.FieldValuesJson);
        var keys = first.RootElement.EnumerateObject().Select(property => property.Name)
            .Union(second.RootElement.EnumerateObject().Select(property => property.Name), StringComparer.Ordinal);
        var diff = new Dictionary<string, object?>();
        foreach (var key in keys)
        {
            var hasA = first.RootElement.TryGetProperty(key, out var a);
            var hasB = second.RootElement.TryGetProperty(key, out var b);
            if (!hasA || !hasB || a.GetRawText() != b.GetRawText()) diff[key] = new { before = hasA ? a.Clone() : (JsonElement?)null, after = hasB ? b.Clone() : (JsonElement?)null };
        }
        return JsonSerializer.SerializeToElement(diff);
    }

    public async Task<ListVersionSnapshot> RestoreAsync(Guid listId, Guid itemId, Guid versionId, Guid actorId, CancellationToken ct)
    {
        var list = await GetListAsync(listId, ct);
        await EnsurePermissionAsync(actorId, list.Id, PermissionMask.Edit, ct);
        await EnsurePermissionAsync(actorId, itemId, PermissionMask.Edit, ct);
        var header = await GetHeaderAsync(list, itemId, ct);
        var existing = await items.GetVersionsAsync(list, itemId, ct);
        var source = existing.FirstOrDefault(version => version.Id == versionId) ?? throw new KeyNotFoundException("List item version not found.");
        var major = header.CurrentPublishedVersionId is { } published ? (await GetVersionAsync(list, published, ct)).MajorVersion : 0;
        var version = Clone(source, ListPublishStatus.Draft, actorId, major,
            existing.Where(item => item.MajorVersion == major).Select(item => item.MinorVersion).DefaultIfEmpty(0).Max() + 1);
        if (!await items.AddVersionAsync(list, header, header.RowVersion, version, ct)) throw new InvalidOperationException("List item changed concurrently.");
        header.LatestVersionId = version.Id; header.PublishStatus = ListPublishStatus.Draft; header.RowVersion++;
        return new(header, version);
    }

    public async Task<int> PublishDueScheduledAsync(DateTimeOffset nowUtc, string correlationId, CancellationToken ct)
    {
        var publishedCount = 0;
        foreach (var list in await lists.GetAllAsync(ct))
        {
            foreach (var header in await items.GetDueScheduledAsync(list, nowUtc, ct))
            {
                ct.ThrowIfCancellationRequested();
                if (header.PublishStatus != ListPublishStatus.Scheduled || header.ScheduledPublishUtc > nowUtc) continue;
                var source = await GetVersionAsync(list, header.LatestVersionId, ct);
                if (source.Status != ListPublishStatus.Scheduled) continue;
                var major = header.CurrentPublishedVersionId is { } currentId
                    ? (await GetVersionAsync(list, currentId, ct)).MajorVersion + 1
                    : Math.Max(1, source.MajorVersion);
                var published = Clone(source, ListPublishStatus.Published, source.AuthorId, major, 0);
                published.PublishedUtc = nowUtc;
                var message = new OutboxMessage
                {
                    Id = Guid.NewGuid(), EventType = "content.published", AggregateId = header.Id.ToString("D"),
                    SiteId = list.SiteId, PayloadJson = JsonSerializer.Serialize(new { listId = list.Id, itemId = header.Id, versionId = published.Id }),
                    CorrelationId = correlationId, Status = "Pending", CreatedUtc = nowUtc
                };
                if (!await items.PublishAsync(list, header, header.RowVersion, published, message, ct)) continue;
                header.CurrentPublishedVersionId = published.Id;
                header.LatestVersionId = published.Id;
                header.PublishStatus = ListPublishStatus.Published;
                header.ScheduledPublishUtc = null;
                header.RowVersion++;
                await IndexPublishedAsync(list, header, published, ct);
                publishedCount++;
            }
        }
        return publishedCount;
    }

    private async Task IndexPublishedAsync(ListDefinition list, ListItem header, ListItemVersion version, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(version.FieldValuesJson);
        var text = document.RootElement.ValueKind == JsonValueKind.Object
            ? string.Join(' ', document.RootElement.EnumerateObject().Select(property => property.Value.ToString()))
            : document.RootElement.ToString();
        var title = header.Id.ToString("D");
        if (document.RootElement.ValueKind == JsonValueKind.Object)
            foreach (var property in document.RootElement.EnumerateObject())
                if (string.Equals(property.Name, "title", StringComparison.OrdinalIgnoreCase))
                {
                    title = property.Value.ToString();
                    break;
                }
        await searchIndex.IndexDocumentAsync(new SearchDocument
        {
            Id = header.Id, ResourceId = header.Id, ParentResourceId = list.Id, SiteId = list.SiteId,
            ResourceType = "ListItem", Title = title, Text = text, PublishStatus = "Published", UpdatedUtc = version.PublishedUtc ?? DateTimeOffset.UtcNow
        }, ct);
    }

    private async Task<IReadOnlyDictionary<string, JsonElement>> ValidateFieldsAsync(ListDefinition list, string json, Guid authorId, Guid? itemId, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new System.ComponentModel.DataAnnotations.ValidationException("Field values must be a JSON object.");
        var values = document.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal);
        var allowed = list.Fields.Select(field => field.InternalName).ToHashSet(StringComparer.Ordinal);
        if (values.Keys.Any(key => !allowed.Contains(key))) throw new System.ComponentModel.DataAnnotations.ValidationException("An unknown list field was supplied.");
        var normalized = await fieldValidation.ValidateAsync(list.Fields, values, list.SiteId, authorId, ct);
        foreach (var field in list.Fields.Where(field => field.IsUnique && normalized.ContainsKey(field.InternalName)))
            if (!await uniqueness.IsUniqueAsync(list, field, normalized[field.InternalName], itemId, ct))
                throw new System.ComponentModel.DataAnnotations.ValidationException($"{field.InternalName} must be unique.");
        return normalized;
    }

    private async Task<ListDefinition> GetListAsync(Guid id, CancellationToken ct) => await lists.GetByIdAsync(id, ct) ?? throw new KeyNotFoundException("List not found.");
    private async Task<ListItem> GetHeaderAsync(ListDefinition list, Guid id, CancellationToken ct) => await items.GetHeaderAsync(list, id, ct) ?? throw new KeyNotFoundException("List item not found.");
    private async Task<ListItemVersion> GetVersionAsync(ListDefinition list, Guid id, CancellationToken ct) => await items.GetVersionAsync(list, id, ct) ?? throw new KeyNotFoundException("List item version not found.");
    private async Task EnsurePermissionAsync(Guid userId, Guid listId, PermissionMask permission, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(userId, listId, permission, ct)) throw new UnauthorizedAccessException("The user does not have the required list permission.");
    }
    private static ListItemVersion Clone(ListItemVersion source, ListPublishStatus status, Guid authorId, int major, int minor) => new()
    {
        Id = Guid.NewGuid(), ListItemId = source.ListItemId, MajorVersion = major, MinorVersion = minor,
        Status = status, FieldValuesJson = source.FieldValuesJson, LocaleValuesJson = source.LocaleValuesJson,
        AuthorId = authorId, ChangeNote = source.ChangeNote, CreatedUtc = DateTimeOffset.UtcNow
    };
}
