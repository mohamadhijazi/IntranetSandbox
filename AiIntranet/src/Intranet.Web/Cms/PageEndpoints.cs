using System.ComponentModel.DataAnnotations;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed record PageRequest(string Title, string Body, string? Slug = null, Dictionary<string,string>? LocalizedBodies = null);

public static class PageEndpoints
{
    public static void MapPages(this RouteGroupBuilder site)
    {
        site.MapGet("/pages/{pageSlug}", async (SiteScope scope, bool? preview, string? locale, HttpContext context,
            IPermissionEvaluator permissions, CancellationToken ct) =>
        {
            if (preview == true) await permissions.RequireAsync(scope, PermissionMask.ViewDraftPreview, ct);
            var page = scope.Page!;
            var revision = page.Visible(preview == true);
            if (revision is null) return Results.NotFound();
            var translations = revision.LocalizedBodies ?? [];
            var body = translations.GetValueOrDefault(locale ?? scope.Site.DefaultLocale)
                ?? translations.GetValueOrDefault(scope.Site.DefaultLocale) ?? revision.Body;
            var mask = await permissions.GetMaskAsync(scope.Actor, page.Id, ct);
            return ContentEndpoints.Cached(context, new
            {
                page.Id, page.Slug, revision.Title, body, revision.Version, revision.Published, revision.UpdatedUtc,
                source = preview == true ? revision.Body : null, localizedBodies = preview == true ? translations : null,
                permissions = SiteEndpoints.Actions(mask)
            });
        });
        site.MapPost("/pages", SaveAsync);
        site.MapPut("/pages/{pageSlug}", SaveAsync);
        site.MapPost("/pages/{pageSlug}/publish", async (SiteScope scope, int? version, PortalStore store,
            IPermissionEvaluator permissions, ISearchIndexAdapter search, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ApprovePublish, ct);
            var page = scope.Page!;
            var draft = page.Versions[^1];
            if (draft.Published || version.HasValue && version != draft.Version) return Results.Conflict();
            var published = draft with { Version = draft.Version + 1, Published = true, AuthorId = scope.Actor, UpdatedUtc = DateTimeOffset.UtcNow };
            page.Versions.Add(published);
            await store.SavePageAsync(page, ct);
            await search.IndexDocumentAsync(new SearchDocument
            {
                Id = page.Id, ResourceId = page.Id, ParentResourceId = scope.Id, SiteId = page.SiteId,
                Title = published.Title, Text = published.Body, ResourceType = "Page", PublishStatus = "Published", UpdatedUtc = published.UpdatedUtc
            }, ct);
            return Results.Ok(new { page.Id, published.Version, published.Published });
        });
    }

    private static async Task<IResult> SaveAsync(SiteScope scope, PageRequest request, int? version, PortalStore store,
        IPermissionEvaluator permissions, CancellationToken ct)
    {
        await permissions.RequireAsync(scope, scope.Page is null ? PermissionMask.Create : PermissionMask.Edit, ct);
        if (request.Body is null || request.Body.Length > 1_000_000 || request.LocalizedBodies?.Count > 40 ||
            request.LocalizedBodies?.Any(k => k.Key.Length > 32 || k.Value is null || k.Value.Length > 1_000_000) == true)
            throw new ValidationException("Invalid page body or translations.");
        var title = SiteEndpoints.Title(request.Title);
        var page = scope.Page ?? new CmsPage(Guid.NewGuid(), scope.Site.Id, scope.Id, SiteEndpoints.Slug(request.Slug, title), []);
        if (scope.Page is null && (await store.PagesAsync(scope.Id, ct)).Any(p => p.Slug == page.Slug))
            return Results.Conflict(new { detail = "A page already uses this URL." });
        if (version.HasValue && version != page.Versions.Count) return Results.Conflict();
        page.Versions.Add(new PageRevision(page.Versions.Count + 1, title, request.Body, scope.Actor, DateTimeOffset.UtcNow, request.LocalizedBodies, false));
        await store.SavePageAsync(page, ct);
        var path = scope.Path + "/pages/" + page.Slug;
        var result = new { page.Id, page.Slug, title, path, version = page.Versions.Count };
        return scope.Page is null ? Results.Created("/api/v1" + path, result) : Results.Ok(result);
    }
}
