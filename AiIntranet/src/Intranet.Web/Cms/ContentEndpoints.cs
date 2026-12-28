using System.Security.Claims;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Application.Exceptions;
using Intranet.Data;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public static class ContentEndpoints
{
    public static string ItemUrl(HttpContext context, Guid id)
    {
        var scope = context.RequestServices.GetRequiredService<SiteScope>();
        return (scope.List is null && scope.Library is null ? context.Request.Path.ToString() : "/api/v1" + scope.ResourcePath + "/items") + "/" + id;
    }

    public static string? Metadata(HttpContext context) => context.Request.Headers.TryGetValue("X-File-Metadata", out var value)
        ? Uri.UnescapeDataString(value.ToString()) : null;

    public static IResult Cached(HttpContext context, object data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonSerializerOptions.Web);
        var tag = $"\"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}\"";
        context.Response.Headers.ETag = tag;
        context.Response.Headers.CacheControl = "private, no-cache";
        return context.Request.Headers.IfNoneMatch.Contains(tag)
            ? Results.StatusCode(304) : Results.Bytes(bytes, "application/json; charset=utf-8");
    }

    public static async Task<IResult> ItemsAsync(HttpContext context, SiteScope scope, bool preview, int? take, int? skip, CancellationToken ct, IReadOnlyList<Guid>? ordered = null)
    {
        var store = context.RequestServices.GetRequiredService<PortalStore>();
        var access = context.RequestServices.GetRequiredService<IPermissionEvaluator>();
        var lookups = context.RequestServices.GetRequiredService<IServerSideLookupResolver>();
        var list = scope.List!;
        var required = preview ? PermissionMask.ViewDraftPreview : PermissionMask.ViewPublished;
        await access.RequireAsync(scope, required, ct);
        var versions = await store.ItemsAsync(list, preview, ct);
        var rows = new List<Intranet.Domain.Entities.ListItemVersion>();
        foreach (var v in versions)
            if (await access.AuthorizeAsync(scope.Actor, v.ListItemId, required | PermissionMask.ViewPublished, ct)) rows.Add(v);
        if (ordered is not null)
        {
            var byId = rows.ToDictionary(v => v.ListItemId);
            rows = ordered.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        }
        var page = rows.Skip(Math.Max(0, skip ?? 0)).Take(Math.Clamp(take ?? 100, 1, 500)).ToArray();
        var raw = page.Select(v => ActiveFields(list, v.FieldValuesJson)).ToArray();
        var resolved = await lookups.ResolveAsync(list, raw, scope.Actor, ct);
        return Cached(context, page.Select((v,i) => new
        {
            id = v.ListItemId, versionId = v.Id, status = v.Status.ToString(), v.MajorVersion, v.MinorVersion, v.CreatedUtc,
            fields = raw[i], display = resolved[i]
        }));
    }

    public static IReadOnlyDictionary<string, JsonElement> ActiveFields(Intranet.Domain.Entities.ListDefinition list, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        foreach (var key in list.RetiredKeys) values.Remove(key);
        return values;
    }

    public static async Task<IResult> FilesAsync(Guid libraryId, Guid? itemId, string? q, string? ext, string? path,
        bool? preview, int? skip, int? take, HttpContext context, ILibraryStore libraries, IPermissionEvaluator access,
        PortalStore store, CancellationToken ct)
    {
        var actor = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var library = await libraries.GetByIdAsync(libraryId, ct);
        if (library is null) return Results.NotFound();
        var required = PermissionMask.ViewPublished | (preview == true ? PermissionMask.ViewDraftPreview : PermissionMask.None);
        if (!await access.AuthorizeAsync(actor, libraryId, required, ct)) return Results.Forbid();
        var result = new List<object>();
        var versions = await store.FilesAsync(library, preview == true, ct);
        foreach (var v in versions.OrderBy(v => v.FolderPath).ThenBy(v => v.FileName))
        {
            if (itemId.HasValue && itemId != v.LibraryItemId ||
                !string.IsNullOrEmpty(q) && !v.FileName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                ext is not null && !v.Extension.TrimStart('.').Equals(ext.TrimStart('.'), StringComparison.OrdinalIgnoreCase) ||
                path is not null && !v.FolderPath.Trim('/').Equals(path.Trim('/'), StringComparison.OrdinalIgnoreCase) ||
                !await access.AuthorizeAsync(actor, v.LibraryItemId, required, ct)) continue;
            result.Add(new
            {
                id = v.LibraryItemId, libraryId, versionId = v.Id, v.FileName, v.Extension, v.NormalizedMimeType, v.SizeBytes,
                v.FolderPath, v.CreatedUtc, v.PublishedUtc, status = v.Status.ToString(), v.MajorVersion, v.MinorVersion,
                fields = JsonSerializer.Deserialize<JsonElement>(v.CustomMetadataJson)
            });
        }
        if (itemId.HasValue) return result.Count == 0 ? Results.NotFound() : Cached(context, result[0]);
        return Cached(context, result.Skip(Math.Max(skip ?? 0, 0)).Take(Math.Clamp(take ?? 100, 1, 500)));
    }

    public static async Task<IResult> DeleteFileAsync(Guid libraryId, Guid itemId, HttpContext context, ILibraryStore libraries,
        IPermissionEvaluator permissions, IRetentionPolicyService retention, CancellationToken ct)
    {
        var actor = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var library = await libraries.GetByIdAsync(libraryId, ct);
        if (library is null || await libraries.GetItemAsync(library, itemId, ct) is not { } item || item.PublishStatus == ListPublishStatus.Archived)
            return Results.NotFound();
        if (!await permissions.AuthorizeAsync(actor, libraryId, PermissionMask.ViewPublished, ct) ||
            !await permissions.AuthorizeAsync(actor, itemId, PermissionMask.Delete, ct)) return Results.Forbid();
        if (item.LegalHold || !await retention.CanDeleteAsync(item.Id, ct)) throw new LegalHoldViolationException();
        await libraries.ArchiveAsync(library, item, ct);
        await context.RequestServices.GetRequiredService<ISearchIndexAdapter>().DeleteDocumentAsync(item.Id, ct);
        return Results.NoContent();
    }
}
