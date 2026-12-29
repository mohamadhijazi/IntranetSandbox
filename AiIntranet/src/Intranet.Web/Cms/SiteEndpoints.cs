using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed record CollectionRequest(string Name, string? Slug = null, FieldDefinition[]? Fields = null, string? Description = null,
    string? TemplateId = null, bool? IncludeContent = null);
public sealed record CollectionNameRequest(string Name, FieldDefinition[]? Fields = null, int? SchemaVersion = null, string? Description = null);
public sealed record SiteSettingsRequest(string Title, string? Description);
public sealed record SiteLink(Guid Id, string Slug, string Title, string Type, string Path,
    string? Status = null, Guid? ParentSubsiteId = null, bool CanEditApp = false, bool HasDraft = false,
    Guid? LibraryId = null, bool CanCreateApp = false)
{
    public string Name => Title;
    public string ApiUrl => "/api/v1" + Path;
}

public sealed class SiteCatalog(ISiteCollectionStore sites, ISubsiteStore subsites, IListDefinitionStore lists,
    ILibraryStore libraries, ICustomAppStore apps, IPermissionEvaluator permissions, PortalStore store, AppAccess access)
{
    public async Task<object> NavigationAsync(Guid actor, bool admin, CancellationToken ct)
    {
        var result = new List<object>();
        foreach (var site in (await sites.GetAllAsync(ct)).OrderBy(s => s.Title))
        {
            if (!await permissions.AuthorizeAsync(actor, site.Id, PermissionMask.ViewPublished, ct)) continue;
            var scope = new SiteScope { Site = site, Actor = actor };
            result.Add(await TreeAsync(scope, false, ct));
        }
        return new { sites = result, canCreateSite = admin, recentSites = Array.Empty<Guid>(), pinnedSites = Array.Empty<Guid>() };
    }

    public async Task<SiteLink[]> LinksAsync(SiteScope scope, string kind, bool preview, CancellationToken ct)
    {
        var links = new List<SiteLink>();
        var siteId = scope.Site.Id;
        var path = scope.Path + "/" + kind + "/";
        Task<bool> Read(Guid id) => permissions.AuthorizeAsync(scope.Actor, id, PermissionMask.ViewPublished, ct);
        switch (kind)
        {
            case "subsites":
                foreach (var s in (await subsites.GetBySiteAsync(siteId, ct)).Where(s => s.ParentSubsiteId == scope.SubsiteId))
                    if (await Read(s.Id)) links.Add(new(s.Id, s.Slug, s.Title, "subsite", path + s.Slug, ParentSubsiteId: s.ParentSubsiteId));
                break;
            case "lists":
                foreach (var l in (await lists.GetBySiteAsync(siteId, ct)).Where(l => l.SubsiteId == scope.SubsiteId))
                    if (await Read(l.Id)) links.Add(new(l.Id, l.Slug, l.Name, "list", path + l.Slug));
                break;
            case "libraries":
                foreach (var l in (await libraries.GetBySiteAsync(siteId, ct)).Where(l => l.SubsiteId == scope.SubsiteId))
                    if (await Read(l.Id)) links.Add(new(l.Id, l.Slug, l.Name, "library", path + l.Slug,
                        CanCreateApp: preview && await permissions.AuthorizeAsync(scope.Actor, l.Id,
                            PermissionMask.Create | PermissionMask.Edit | PermissionMask.ViewDraftPreview, ct)));
                break;
            case "pages":
                foreach (var page in await store.PagesAsync(scope.Id, ct))
                {
                    var draft = preview && await permissions.AuthorizeAsync(scope.Actor, page.Id, PermissionMask.ViewDraftPreview, ct);
                    if (await Read(page.Id) && page.Visible(draft) is { } version)
                        links.Add(new(page.Id, page.Slug, version.Title, "page", path + page.Slug, version.Published ? "Published" : "Draft"));
                }
                break;
            case "apps":
                foreach (var app in (await apps.GetBySiteAsync(siteId, ct)).Where(a => a.SubsiteId == scope.SubsiteId))
                {
                    var canPreview = preview && await access.CanReadAsync(app, scope.Actor, true, ct);
                    var published = await access.CanReadAsync(app, scope.Actor, false, ct);
                    if (!published && !canPreview) continue;
                    var canEdit = canPreview && app.LibraryId is Guid library &&
                        await permissions.AuthorizeAsync(scope.Actor, library, PermissionMask.Edit, ct);
                    links.Add(new(app.Id, app.Id.ToString("D"), app.Name, "app", path + app.Id,
                        published ? "Published" : "Draft", CanEditApp: canEdit,
                        HasDraft: canPreview && (!published || app.Revision != app.PublishedRevision), LibraryId: app.LibraryId));
                }
                break;
        }
        return links.OrderBy(l => l.Title).ToArray();
    }

    public async Task<object> TreeAsync(SiteScope scope, bool preview, CancellationToken ct)
    {
        var mask = await permissions.GetMaskAsync(scope.Actor, scope.Id, ct);
        var crumbs = new List<object> { new { scope.Site.Title, path = "/sites/" + scope.Site.Slug } };
        var path = "/sites/" + scope.Site.Slug;
        foreach (var subsite in scope.Ancestors)
        {
            path += "/subsites/" + subsite.Slug;
            crumbs.Add(new { subsite.Title, path });
        }
        return new
        {
            scope.Id, siteId = scope.Site.Id, scope.SubsiteId, scope.Title, scope.Path, apiUrl = scope.Api,
            slug = scope.Ancestors.LastOrDefault()?.Slug ?? scope.Site.Slug, description = scope.SubsiteId is null ? scope.Site.Description : null,
            scope.Site.DefaultLocale, breadcrumbs = crumbs, permissions = SiteEndpoints.Actions(mask),
            chatEnabled = preview && await Setup.ChatSettings.EnabledAsync(store, ct),
            subsites = await LinksAsync(scope, "subsites", preview, ct), lists = await LinksAsync(scope, "lists", preview, ct),
            libraries = await LinksAsync(scope, "libraries", preview, ct), pages = await LinksAsync(scope, "pages", preview, ct),
            apps = await LinksAsync(scope, "apps", preview, ct)
        };
    }
}

public static class SiteEndpoints
{
    public static string[] Actions(PermissionMask mask) => Enum.GetValues<PermissionMask>()
        .Where(p => p != PermissionMask.None && mask.HasFlag(p)).Select(p => p.ToString()).ToArray();

    public static string Slug(string? value, string? fallback = null)
    {
        var slug = value?.Trim() ?? Regex.Replace(fallback?.Trim().ToLowerInvariant() ?? "", "[^a-z0-9]+", "-").Trim('-');
        if (!Regex.IsMatch(slug, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z") || Guid.TryParse(slug, out _) || slug == "by-slug")
            throw new ValidationException("Use a URL key of up to 63 lowercase letters, digits or hyphens.");
        return slug;
    }

    public static string Title(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim().Length > 256
        ? throw new ValidationException("Enter a name of up to 256 characters.") : value.Trim();

    public static async Task RequireAsync(this IPermissionEvaluator permissions, SiteScope scope, PermissionMask mask, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(scope.Actor, scope.ResourceId, mask, ct))
            throw new UnauthorizedAccessException("This action requires " + mask + " permission.");
    }

    public static void MapCatalog(this RouteGroupBuilder site)
    {
        site.MapGet("", TreeAsync);
        site.MapPut("", async (SiteSettingsRequest request, SiteScope scope, ISiteCollectionStore sites,
            IPermissionEvaluator permissions, CancellationToken ct) =>
        {
            if (scope.SubsiteId is not null) return Results.NotFound();
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            if (request.Description?.Length > 4000) throw new ValidationException("Description must be at most 4000 characters.");
            scope.Site.Title = Title(request.Title);
            scope.Site.Description = request.Description?.Trim();
            await sites.UpdateAsync(scope.Site, ct);
            return Results.NoContent();
        });
        site.MapGet("/tree", TreeAsync);
        foreach (var kind in new[] { "subsites", "lists", "libraries", "pages", "apps" })
            site.MapGet("/" + kind, async (SiteScope scope, SiteCatalog catalog, bool? preview, CancellationToken ct) =>
                Results.Ok(await catalog.LinksAsync(scope, kind, preview == true, ct)));

        site.MapPost("/subsites", async (CreateSubsiteRequest request, SiteScope scope, ISubsiteStore subsites,
            ISecurityGroupStore groups, PortalStore store, IPermissionEvaluator permissions, HttpContext http,
            TemplatePlanner planner, TemplateProvisioner provisioner, CancellationToken ct) =>
        {
            if (request.ParentSubsiteId is { } parent && parent != scope.SubsiteId)
            {
                if (scope.SubsiteId.HasValue) return Results.BadRequest(new { detail = "Use the parent subsite URL." });
                var children = await subsites.GetBySiteAsync(scope.Site.Id, ct);
                var chain = new Stack<Subsite>();
                Guid? cursor = parent;
                while (cursor.HasValue)
                {
                    var child = children.FirstOrDefault(s => s.Id == cursor);
                    if (child is null || chain.Count >= 32) return Results.NotFound();
                    chain.Push(child);
                    cursor = child.ParentSubsiteId;
                }
                scope.Ancestors.AddRange(chain);
            }
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            if (!request.InheritPermissions) await permissions.RequireAsync(scope, PermissionMask.ManagePermissions, ct);
            if (scope.Ancestors.Count >= 32) throw new ValidationException("Maximum subsite depth reached.");
            using var plan = await planner.PrepareAsync(request.TemplateId, "Site", request.IncludeContent, http, scope, ct);
            var childSite = await subsites.CreateAsync(new Subsite
            {
                Id = Guid.NewGuid(), SiteCollectionId = scope.Site.Id, ParentSubsiteId = scope.SubsiteId,
                Title = Title(request.Title), Slug = Slug(request.Slug), InheritPermissions = request.InheritPermissions
            }, ct);
            if (!request.InheritPermissions)
            {
                var resource = await groups.GetSecurableObjectAsync(childSite.Id, ct) ?? throw new InvalidOperationException("Missing subsite ACL.");
                await store.ReplacePermissionsAsync(resource, false, [new PermissionEntry
                {
                    Id = Guid.NewGuid(), SecurableObjectId = childSite.Id, PrincipalType = PermissionPrincipalType.User,
                    PrincipalId = scope.Actor.ToString("D"), Mask = PermissionLevels.Owner
                }], ct);
            }
            if (plan != null)
                await provisioner.ApplyAsync(plan, TemplateProvisioner.Child(scope, childSite), http.TraceIdentifier, ct);
            return Created(scope, childSite.Id, childSite.Slug, childSite.Title, "subsites");
        });
        site.MapPost("/lists", CreateListAsync);
        site.MapPost("/libraries", CreateLibraryAsync);
        site.MapGet("/lists/{listId}", SchemaAsync);
        site.MapGet("/libraries/{libraryId}", SchemaAsync);
        site.MapPut("/lists/{listId}", UpdateCollectionAsync);
        site.MapPut("/libraries/{libraryId}", UpdateCollectionAsync);
        site.MapGet("/columns", () => Results.Ok(new
        {
            types = Enum.GetNames<FieldType>(), numbers = Enum.GetNames<NumberSubtype>(), formats = Enum.GetNames<RichTextOutputFormat>()
        }));
        site.MapGet("/ai/providers", async (PortalStore store, CancellationToken ct) =>
        {
            var available = new List<object>();
            foreach (var id in Intranet.Web.Setup.IntegrationEndpoints.ModelIds)
            {
                var provider = await store.SettingAsync<Intranet.Infrastructure.Ai.ProviderSettings>("ai/" + id, ct);
                if (provider is { Enabled: true }) available.Add(new { id, models = provider.AllowedModels });
            }
            return Results.Ok(available);
        });
        site.MapPages();
        site.MapAccess();
    }

    private static async Task<IResult> TreeAsync(SiteScope scope, SiteCatalog catalog, bool? preview, CancellationToken ct)
        => Results.Ok(await catalog.TreeAsync(scope, preview == true, ct));

    private static async Task<IResult> SchemaAsync(SiteScope scope, IPermissionEvaluator permissions, CancellationToken ct)
    {
        var mask = await permissions.GetMaskAsync(scope.Actor, scope.ResourceId, ct);
        return Results.Ok(new
        {
            id = scope.ResourceId, siteId = scope.Site.Id, scope.SubsiteId, path = scope.ResourcePath,
            name = scope.List?.Name ?? scope.Library!.Name, slug = scope.List?.Slug ?? scope.Library!.Slug,
            description = scope.List?.Description ?? scope.Library?.Description,
            fields = scope.List?.Fields ?? scope.Library!.Fields, schemaVersion = scope.List?.SchemaVersion, permissions = Actions(mask)
        });
    }

    private static string? Description(string? value) => value?.Length > 4000
        ? throw new ValidationException("Description must be at most 4000 characters.") : value?.Trim();

    private static async Task<IResult> UpdateCollectionAsync(CollectionNameRequest request, SiteScope scope,
        IListDefinitionStore lists, ILibraryStore libraries, IPermissionEvaluator permissions, CancellationToken ct)
    {
        await permissions.RequireAsync(scope, PermissionMask.ManageList, ct);
        var name = Title(request.Name);
        if (scope.List is { } list)
        {
            if (request.SchemaVersion is int version && version != list.SchemaVersion)
                throw new InvalidOperationException("List settings changed. Reload before saving.");
            if (request.Fields is { } fields)
            {
                var updated = await ColumnSchema.BuildAsync(list.Id, fields, scope, lists, permissions, ct);
                for (var i = 0; i < updated.Count; i++)
                {
                    var field = updated[i];
                    var previous = list.Fields.FirstOrDefault(f => f.InternalName.Equals(field.InternalName, StringComparison.OrdinalIgnoreCase));
                    if (previous is not null)
                    {
                        if (previous.Type != field.Type || previous.InternalName != field.InternalName)
                            throw new ValidationException("Existing column keys and types cannot change. Edit the display label instead.");
                        updated[i] = field with { Id = previous.Id };
                    }
                    else if (fields[i].ListId.HasValue || list.Fields.Any(f => f.Id == fields[i].Id) ||
                             list.RetiredKeys.Contains(field.InternalName, StringComparer.OrdinalIgnoreCase))
                        throw new ValidationException("Choose a new API key. Existing and removed keys are reserved for version history.");
                }
                var removed = list.Fields.Select(f => f.InternalName).Except(updated.Select(f => f.InternalName)).ToArray();
                if (removed.Length > 0)
                {
                    var related = (await lists.GetAllAsync(ct)).Where(l => l.Id != list.Id).SelectMany(l => l.Fields).Concat(updated);
                    if (related.Any(f => f.TargetListId == list.Id && (removed.Contains(f.DisplayField) ||
                        removed.Intersect(JsonSerializer.Deserialize<string[]>(f.ExtraFieldsJson) ?? []).Any())))
                        throw new ValidationException("A lookup still uses a column selected for removal.");
                    list.RetiredKeys.AddRange(removed);
                }
                list.Fields.Clear();
                list.Fields.AddRange(updated);
            }
            list.Name = name;
            if (request.Description != null) list.Description = Description(request.Description);
            await lists.UpdateAsync(list, ct);
        }
        else if (scope.Library is { } library)
        {
            library.Name = name;
            if (request.Description != null) library.Description = Description(request.Description);
            await libraries.UpdateAsync(library, ct);
        }
        else return Results.NotFound();
        return Results.NoContent();
    }

    private static async Task<IResult> CreateListAsync(CollectionRequest request, SiteScope scope, IListDefinitionStore lists,
        IDynamicListMigrationService migrations, IPermissionEvaluator permissions, HttpContext http,
        TemplatePlanner planner, TemplateProvisioner provisioner, CancellationToken ct)
    {
        await permissions.RequireAsync(scope, PermissionMask.ManageList, ct);
        var name = Title(request.Name);
        var slug = Slug(request.Slug, name);
        if ((await lists.GetBySiteAsync(scope.Site.Id, ct)).Any(l => l.SubsiteId == scope.SubsiteId && l.Slug == slug))
            throw new InvalidOperationException("A list already uses this URL.");
        if (!string.IsNullOrWhiteSpace(request.TemplateId))
            return await FromTemplateAsync(request, scope, "List", "lists", name, slug, http, planner, provisioner, ct);
        var id = Guid.NewGuid();
        var fields = await ColumnSchema.BuildAsync(id, request.Fields ?? [], scope, lists, permissions, ct);
        if (fields.Count == 0) fields.Add(new FieldDefinition { ListId = id, InternalName = "Title", Type = FieldType.SingleLineText, IsRequired = true, MaxLength = 256 });
        await migrations.CreateAsync(new ListDefinition
        {
            Id = id, SiteId = scope.Site.Id, SubsiteId = scope.SubsiteId, ContentDatabaseId = scope.Site.ContentDatabaseId,
            Name = name, Description = Description(request.Description), TableName = "list_" + id.ToString("N"), Slug = slug, Fields = fields
        }, ct);
        return Created(scope, id, slug, name, "lists", fields);
    }

    private static async Task<IResult> CreateLibraryAsync(CollectionRequest request, SiteScope scope, ILibraryStore libraries,
        IListDefinitionStore lists, IPermissionEvaluator permissions, HttpContext http, TemplatePlanner planner,
        TemplateProvisioner provisioner, CancellationToken ct)
    {
        await permissions.RequireAsync(scope, PermissionMask.ManageList, ct);
        var name = Title(request.Name);
        var slug = Slug(request.Slug, name);
        if ((await libraries.GetBySiteAsync(scope.Site.Id, ct)).Any(l => l.SubsiteId == scope.SubsiteId && l.Slug == slug))
            throw new InvalidOperationException("A library already uses this URL.");
        if (!string.IsNullOrWhiteSpace(request.TemplateId))
            return await FromTemplateAsync(request, scope, "Library", "libraries", name, slug, http, planner, provisioner, ct);
        var id = Guid.NewGuid();
        var fields = await ColumnSchema.BuildAsync(id, request.Fields ?? [], scope, lists, permissions, ct);
        await libraries.CreateAsync(new LibraryDefinition
        {
            Id = id, SiteId = scope.Site.Id, SubsiteId = scope.SubsiteId, ContentDatabaseId = scope.Site.ContentDatabaseId,
            Name = name, Description = Description(request.Description), Slug = slug, Fields = fields
        }, ct);
        return Created(scope, id, slug, name, "libraries", fields);
    }

    private static async Task<IResult> FromTemplateAsync(CollectionRequest request, SiteScope scope, string kind, string path,
        string name, string slug, HttpContext http, TemplatePlanner planner, TemplateProvisioner provisioner, CancellationToken ct)
    {
        if (request.Fields is { Length: > 0 })
            throw new ValidationException("Choose a template or specify the columns for a blank collection.");
        using var plan = await planner.PrepareAsync(request.TemplateId, kind, request.IncludeContent, http, scope, ct)
            ?? throw new KeyNotFoundException("Template not found.");
        var source = plan.Package.Nodes.Single().Collections.Single();
        await provisioner.ApplyAsync(plan, scope, http.TraceIdentifier, ct, name, slug, Description(request.Description));
        return Created(scope, plan.Map(source.Id), slug, name, path);
    }

    private static IResult Created(SiteScope scope, Guid id, string slug, string name, string kind, List<FieldDefinition>? fields = null)
    {
        var path = $"{scope.Path}/{kind}/{slug}";
        return Results.Created("/api/v1" + path, new { id, slug, name, title = name, path, fields, apiUrl = "/api/v1" + path });
    }
}
