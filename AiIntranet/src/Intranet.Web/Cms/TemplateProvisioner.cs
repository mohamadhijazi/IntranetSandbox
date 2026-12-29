using System.Text;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed class TemplateProvisioner(ISubsiteStore subsites, IDynamicListMigrationService migrations,
    IListViewStore views, ILibraryStore libraries, IListItemVersioningService versioning, ILibraryUploadService uploads,
    FilePublisher publisher, PortalStore store, ISearchIndexAdapter search, ISkillDocumentStore skills,
    ISkillGovernanceService governance, ICustomAppStore apps)
{
    public async Task ApplyAsync(TemplatePlan plan, SiteScope target, string correlation,
        CancellationToken ct, string? name = null, string? slug = null, string? description = null)
    {
        var nodes = plan.Package.Nodes;
        var scopes = new Dictionary<Guid, SiteScope> { [nodes[0].Id] = target };
        var destinations = new Dictionary<Guid, LibraryDefinition>();
        var appFiles = new Dictionary<Guid, AppFile>();
        var appAssets = nodes.SelectMany(n => n.Apps).SelectMany(a => a.Files).Select(f => f.VersionId).ToHashSet();
        var appFolders = nodes.SelectMany(n => n.Apps).ToDictionary(a => $"app-{a.Id:N}", a => $"app-{plan.Map(a.Id):N}");
        string Folder(string path) => appFolders.GetValueOrDefault(path.Trim('/'), path.Trim('/'));
        string RebindLinks(string text)
        {
            if (nodes[0].SourcePath is { Length: > 0 } original)
                text = text.Replace(original + "/", target.Path + "/", StringComparison.Ordinal);
            foreach (var pair in appFolders) text = text.Replace(pair.Key, pair.Value, StringComparison.OrdinalIgnoreCase);
            foreach (var node in nodes)
            {
                foreach (var id in node.Collections.Select(c => c.Id).Concat(node.Apps.Select(a => a.Id)))
                    text = text.Replace(id.ToString("D"), plan.Map(id).ToString("D"), StringComparison.OrdinalIgnoreCase);
            }
            return text;
        }
        foreach (var node in nodes)
        {
            if (node.ParentId is not Guid parentId) continue;
            var parent = scopes[parentId];
            var child = await subsites.CreateAsync(new Subsite
            {
                Id = Guid.NewGuid(), SiteCollectionId = target.Site.Id, ParentSubsiteId = parent.SubsiteId,
                Title = node.Title, Slug = node.Slug, InheritPermissions = true
            }, ct);
            scopes[node.Id] = Child(parent, child);
        }

        foreach (var node in nodes)
        {
            var scope = scopes[node.Id];
            foreach (var source in node.Collections)
            {
                var id = plan.Map(source.Id);
                var columns = source.Fields.Select((f, position) => f with
                {
                    Id = Guid.NewGuid(), ListId = id, DisplayOrder = position,
                    TargetListId = f.TargetListId is Guid lookup ? plan.Map(lookup) : null,
                    TargetSiteId = f.TargetListId.HasValue ? target.Site.Id : null,
                    TargetContentDatabaseId = f.TargetListId.HasValue ? target.Site.ContentDatabaseId.ToString() : null
                }).ToList();
                if (source.Kind == "List")
                {
                    await migrations.CreateAsync(new ListDefinition
                    {
                        Id = id, SiteId = target.Site.Id, SubsiteId = scope.SubsiteId, ContentDatabaseId = target.Site.ContentDatabaseId,
                        TableName = "list_" + id.ToString("N"), Name = name ?? source.Name, Slug = slug ?? source.Slug,
                        Description = description ?? source.Description, Fields = columns
                    }, ct);
                    foreach (var view in source.Views)
                        await views.SaveAsync(new ListView
                        {
                            Id = Guid.NewGuid(), ListId = id, FilterJson = view.FilterJson, SortJson = view.SortJson,
                            VisibleFields = view.VisibleFields, ViewType = view.ViewType, PageSize = view.PageSize
                        }, ct);
                }
                else
                {
                    var library = new LibraryDefinition
                    {
                        Id = id, SiteId = target.Site.Id, SubsiteId = scope.SubsiteId, ContentDatabaseId = target.Site.ContentDatabaseId,
                        Name = name ?? source.Name, Slug = slug ?? source.Slug, Fields = columns, Description = description ?? source.Description
                    };
                    await libraries.CreateAsync(library, ct);
                    destinations[source.Id] = library;
                    foreach (var folder in source.Folders.Select(Folder).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
                        await store.SetFolderAsync(id, folder, true, ct);
                }
            }
        }

        foreach (var (source, row) in plan.Ordered)
        {
            var values = JsonSerializer.Serialize(plan.Values(source, row));
            if (row.File is not { } file)
            {
                var listId = plan.Map(source.Id);
                var draft = await versioning.CreateDraftAsync(listId, target.Actor, values, row.LocaleValuesJson, "Created from template", ct);
                await versioning.PublishAsync(listId, draft.Header.Id, target.Actor, correlation, ct);
                plan.Ids.Add(row.Id, draft.Header.Id);
                continue;
            }
            var library = destinations[source.Id];
            await using var input = plan.Open(file);
            // Rebind links in app source and its two Markdown documents only. Ordinary files remain byte-identical.
            using var adjusted = appAssets.Contains(file.VersionId) ? new MemoryStream() : null;
            if (adjusted != null)
            {
                using var reader = new StreamReader(input, Encoding.UTF8, leaveOpen: true);
                var text = RebindLinks(await reader.ReadToEndAsync(ct));
                await adjusted.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
                adjusted.Position = 0;
            }
            var uploaded = await uploads.UploadAsync(library.Id, null, target.Actor, file.Name, "application/octet-stream",
                adjusted?.Length ?? file.Length, adjusted ?? input, ct, "/" + Folder(file.Folder), values);
            plan.Ids.Add(row.Id, uploaded.Item.Id);
            plan.Ids.Add(file.VersionId, uploaded.Version.Id);
            if (appAssets.Contains(file.VersionId))
                appFiles[file.VersionId] = new(file.Name, uploaded.Item.Id, uploaded.Version.Id);
            else await publisher.PublishAsync(library, uploaded.Item, uploaded.Version, correlation, ct);
        }

        if (plan.Package.Kind != "Site") return;
        var defaults = await skills.GetAllAsync(ct);
        foreach (var node in nodes)
        {
            var scope = scopes[node.Id];
            foreach (var skill in node.Skills)
            {
                var draft = defaults.FirstOrDefault(s => s.SiteId == target.Site.Id && s.SubsiteId == scope.SubsiteId &&
                    s.AppId == null && s.FileName == skill.Name) ?? new SkillDocument
                {
                    Id = Guid.NewGuid(), SiteId = target.Site.Id, SubsiteId = scope.SubsiteId, Kind = skill.Kind,
                    Scope = scope.SubsiteId == null ? SkillScope.SiteCollection : SkillScope.Subsite,
                    FileName = skill.Name, DraftMarkdown = ""
                };
                if (draft.PublishedMarkdown == skill.Markdown) continue;
                draft.DraftMarkdown = skill.Markdown;
                await governance.SaveDraftAsync(draft, ct);
            }
            if (!plan.WithContent) continue;
            foreach (var page in node.Pages)
            {
                var revision = new PageRevision(1, page.Title, RebindLinks(page.Body), target.Actor, DateTimeOffset.UtcNow,
                    page.Translations?.ToDictionary(t => t.Key, t => RebindLinks(t.Value)), true);
                var created = new CmsPage(Guid.NewGuid(), target.Site.Id, scope.Id, page.Slug, [revision]);
                await store.SavePageAsync(created, ct);
                await search.IndexDocumentAsync(new SearchDocument
                {
                    Id = created.Id, ResourceId = created.Id, ParentResourceId = scope.Id, SiteId = target.Site.Id,
                    Title = page.Title, Text = revision.Body, ResourceType = "Page", PublishStatus = "Published", UpdatedUtc = revision.UpdatedUtc
                }, ct);
            }
            // Copied executable content must be reviewed in the destination before activation.
            foreach (var app in node.Apps)
                await apps.SaveAsync(new CustomApp
                {
                    Id = plan.Map(app.Id), SiteId = target.Site.Id, SubsiteId = scope.SubsiteId,
                    Name = app.Name, Status = "Draft", CreatedByUserId = target.Actor,
                    LibraryId = plan.Map(app.LibraryId), DraftHtml = "", Revision = 1,
                    DraftFiles = app.Files.Select(f => appFiles[f.VersionId]).ToArray()
                }, ct);
        }
    }

    public static SiteScope Child(SiteScope parent, Subsite subsite)
    {
        var result = new SiteScope { Site = parent.Site, Actor = parent.Actor };
        result.Ancestors.AddRange(parent.Ancestors);
        result.Ancestors.Add(subsite);
        return result;
    }
}
