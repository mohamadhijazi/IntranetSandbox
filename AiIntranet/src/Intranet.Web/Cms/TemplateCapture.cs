using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed class TemplateCapture(ISubsiteStore subsites, IListDefinitionStore lists, ILibraryStore libraries,
    IListViewStore views, PortalStore store, IPermissionEvaluator permissions, ISkillGovernanceService skills,
    ICustomAppStore apps, AppAccess appAccess)
{
    public async Task<TemplatePackage> CaptureAsync(SiteScope scope, bool content, CancellationToken ct)
    {
        var actor = scope.Actor;
        var site = scope.Site;
        var level = scope.List != null ? "List" : scope.Library != null ? "Library" : "Site";
        await permissions.RequireAsync(scope, level == "Site" ? PermissionMask.ManageSite : PermissionMask.ManageList, ct);
        var root = new TemplateNode(scope.Id, null, scope.Title, scope.Ancestors.LastOrDefault()?.Slug ?? site.Slug)
            { SourcePath = scope.Path };
        var package = new TemplatePackage(level, content, [root],
            level == "Site" && scope.SubsiteId == null ? site.Description : null, site.DefaultLocale, site.EnabledLocalesJson);
        if (scope.List != null) root.Collections.Add(await ListAsync(scope.List));
        else if (scope.Library != null) root.Collections.Add(await LibraryAsync(scope.Library));
        else
        {
            var children = await subsites.GetBySiteAsync(site.Id, ct);
            var definitions = await lists.GetBySiteAsync(site.Id, ct);
            var documents = await libraries.GetBySiteAsync(site.Id, ct);
            var publishedSkills = await skills.GetPublishedSkillsAsync(site.Id, ct);
            var applications = content ? await apps.GetBySiteAsync(site.Id, ct) : [];
            for (var i = 0; i < package.Nodes.Count; i++)
            {
                var node = package.Nodes[i];
                Guid? subsite = node.Id == site.Id ? null : node.Id;
                foreach (var child in children.Where(s => s.ParentSubsiteId == subsite))
                    if (await CanRead(child.Id))
                        package.Nodes.Add(new TemplateNode(child.Id, node.Id, child.Title, child.Slug)
                            { SourcePath = node.SourcePath + "/subsites/" + child.Slug });
                foreach (var list in definitions.Where(l => l.SubsiteId == subsite))
                    if (await CanRead(list.Id)) node.Collections.Add(await ListAsync(list));
                foreach (var library in documents.Where(l => l.SubsiteId == subsite))
                    if (await CanRead(library.Id)) node.Collections.Add(await LibraryAsync(library));
                foreach (var skill in publishedSkills.Where(s => s.SiteId == site.Id && s.SubsiteId == subsite &&
                    s.Scope is SkillScope.SiteCollection or SkillScope.Subsite && s.AppId == null))
                    node.Skills.Add(new(skill.FileName, skill.Kind, skill.PublishedMarkdown!));
                if (!content) continue;
                foreach (var page in await store.PagesAsync(node.Id, ct))
                    if (page.Visible(false) is { } version && await CanRead(page.Id))
                        node.Pages.Add(new(page.Slug, version.Title, version.Body, version.LocalizedBodies));
                foreach (var app in applications.Where(a => a.SubsiteId == subsite && a.Status == "Published"))
                {
                    if (app.LibraryId is not Guid libraryId || !await appAccess.CanReadAsync(app, actor, false, ct)) continue;
                    var collection = node.Collections.FirstOrDefault(c => c.Id == libraryId);
                    if (collection == null || !app.PublishedFiles.All(f => collection.Items.Any(it => it.File?.VersionId == f.VersionId))) continue;
                    node.Apps.Add(new(app.Id, app.Name, libraryId, app.PublishedFiles));
                }
            }
        }
        return package;

        Task<bool> CanRead(Guid id) => permissions.AuthorizeAsync(actor, id, PermissionMask.ViewPublished, ct);

        async Task<TemplateCollection> ListAsync(ListDefinition list)
        {
            var snapshot = new TemplateCollection(list.Id, "List", list.Name, list.Slug, list.Description, list.Fields)
            {
                Views = await views.GetByListAsync(list.Id, ct)
            };
            if (content)
                foreach (var row in await store.ItemsAsync(list, false, ct))
                    if (await CanRead(row.ListItemId))
                        snapshot.Items.Add(new(row.ListItemId, Values(list.Fields, row.FieldValuesJson), row.LocaleValuesJson));
            return snapshot;
        }

        async Task<TemplateCollection> LibraryAsync(LibraryDefinition library)
        {
            var snapshot = new TemplateCollection(library.Id, "Library", library.Name, library.Slug, library.Description, library.Fields)
            {
                Folders = await store.FoldersAsync(library.Id, ct)
            };
            if (content)
                foreach (var version in await store.FilesAsync(library, false, ct))
                    if (await CanRead(version.LibraryItemId))
                        snapshot.Items.Add(new(version.LibraryItemId, Values(library.Fields, version.CustomMetadataJson),
                            File: new(version.Id, version.FileName, version.FolderPath, version.SizeBytes, version.Sha256)));
            return snapshot;
        }
    }

    private static Dictionary<string, JsonElement> Values(List<FieldDefinition> fields, string json)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(json)
            ?? throw new ValidationException("Invalid source metadata.");
        // Retired columns can still be present in old published versions.
        return fields.Where(f => f.Type != FieldType.Computed && values.ContainsKey(f.InternalName))
            .ToDictionary(f => f.InternalName, f => values[f.InternalName]);
    }
}
