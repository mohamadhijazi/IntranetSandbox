using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Data.Configuration;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;
using Microsoft.Extensions.Options;

namespace Intranet.Web.Cms;

public sealed class TemplatePlan(TemplateArchive archive, bool content) : IDisposable
{
    public TemplatePackage Package => archive.Package;
    public bool WithContent { get; } = content && archive.Package.IncludeContent;
    public Dictionary<Guid, Guid> Ids { get; } = [];
    public List<(TemplateCollection Collection, TemplateItem Row)> Ordered { get; } = [];
    public Stream Open(TemplateFile file) => archive.OpenFile(file.VersionId);
    public void Dispose() => archive.Dispose();
    public Guid Map(Guid id) => Ids.GetValueOrDefault(id, id);

    public Dictionary<string, JsonElement> Values(TemplateCollection collection, TemplateItem row)
    {
        var result = new Dictionary<string, JsonElement>(row.Values);
        foreach (var field in collection.Fields)
        {
            if (!result.TryGetValue(field.InternalName, out var value) || value.ValueKind == JsonValueKind.Null) continue;
            result[field.InternalName] = field.Type switch
            {
                FieldType.Lookup => JsonSerializer.SerializeToElement(Map(value.GetGuid())),
                FieldType.MultiLookup => JsonSerializer.SerializeToElement(value.EnumerateArray().Select(v => Map(v.GetGuid()))),
                FieldType.MediaReference => RemapMedia(value),
                _ => value
            };
        }
        return result;
    }

    private JsonElement RemapMedia(JsonElement value)
    {
        var media = value.Deserialize<Dictionary<string,JsonElement>>()!;
        foreach (var key in new[] { "libraryId", "itemId", "versionId" })
            if (media.TryGetValue(key, out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var guid))
                media[key] = JsonSerializer.SerializeToElement(Map(guid));
        return JsonSerializer.SerializeToElement(media);
    }
}

// Check permissions, external dependencies, upload policy and dependency order before creating a destination.
public sealed class TemplatePlanner(ITemplateRecordStore records, ITemplateService packages, IPermissionEvaluator permissions,
    IListDefinitionStore lists, IFieldReferenceValidator references, PortalStore store, IOptions<LibraryUploadOptions> defaults)
{
    public async Task<TemplatePlan?> PrepareAsync(string? key, string kind, bool? includeContent,
        HttpContext http, SiteScope? target, CancellationToken ct)
    {
        var archive = await TemplateEndpoints.OpenAsync(key, kind, http.User, records, packages, ct);
        if (archive == null) return null;
        var plan = new TemplatePlan(archive, includeContent != false);
        try
        {
            var package = plan.Package;
            var actor = Guid.Parse(http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
            var definitions = package.Nodes.SelectMany(n => n.Collections).ToArray();
            if (target != null)
            {
                if (definitions.Length > 0) await permissions.RequireAsync(target, PermissionMask.ManageList, ct);
                if (plan.WithContent) await permissions.RequireAsync(target, PermissionMask.Create | PermissionMask.ApprovePublish, ct);
            }
            var depths = new Dictionary<Guid,int>();
            foreach (var node in package.Nodes)
            {
                var depth = node.ParentId is Guid parent ? depths[parent] + 1 :
                    (target?.Ancestors.Count ?? 0) + (target != null && kind == "Site" ? 1 : 0);
                if (depth > 32) throw new ValidationException("This template exceeds the maximum subsite depth.");
                depths[node.Id] = depth;
                foreach (var app in node.Apps) plan.Ids.Add(app.Id, Guid.NewGuid());
            }
            foreach (var c in definitions) plan.Ids.Add(c.Id, Guid.NewGuid());
            foreach (var field in definitions.SelectMany(c => c.Fields).Where(f => f.TargetListId.HasValue))
            {
                var id = field.TargetListId!.Value;
                if (plan.Ids.ContainsKey(id)) continue;
                if (target == null || await lists.GetByIdAsync(id, ct) is not { } source || source.SiteId != target.Site.Id ||
                    !await permissions.AuthorizeAsync(actor, id, PermissionMask.ViewPublished, ct))
                    throw new ValidationException($"Column {field.InternalName} needs a lookup list outside this template. Use the original site or save a site template containing both lists.");
            }
            if (plan.WithContent) await OrderContentAsync(plan, definitions, target?.Site.Id ?? Guid.Empty, actor, ct);
            return plan;
        }
        catch { plan.Dispose(); throw; }
    }

    private async Task OrderContentAsync(TemplatePlan plan, TemplateCollection[] definitions, Guid siteId, Guid actor, CancellationToken ct)
    {
        var policy = await store.SettingAsync<LibraryUploadOptions>("library-upload", ct) ?? defaults.Value;
        var rows = definitions.SelectMany(c => c.Items.Select(row => (Collection: c, Row: row))).ToDictionary(r => r.Row.Id);
        var pending = new Dictionary<Guid,int>();
        var dependents = new Dictionary<Guid,List<Guid>>();
        var ready = new Queue<Guid>();
        foreach (var (id, pair) in rows)
        {
            var (collection, row) = pair;
            if (row.File is { } file)
            {
                var extension = Path.GetExtension(file.Name);
                if (file.Length > policy.MaxUploadBytes || (policy.BlockedExtensions ?? []).Contains(extension, StringComparer.OrdinalIgnoreCase) ||
                    policy.AllowedExtensions is { Length: > 0 } && !policy.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    throw new ValidationException($"File {file.Name} is blocked by the upload policy. Choose structure only.");
            }
            var dependencies = new HashSet<Guid>();
            foreach (var field in collection.Fields)
            {
                if (!row.Values.TryGetValue(field.InternalName, out var value) || value.ValueKind == JsonValueKind.Null) continue;
                Guid? parent = field.TargetListId;
                if (field.Type == FieldType.MediaReference) parent = value.GetProperty("libraryId").GetGuid();
                if (parent.HasValue && plan.Ids.ContainsKey(parent.Value))
                {
                    IEnumerable<Guid> ids = field.Type switch
                    {
                        FieldType.MediaReference => [value.GetProperty("itemId").GetGuid()],
                        FieldType.MultiLookup => value.EnumerateArray().Select(v => v.GetGuid()),
                        _ => [value.GetGuid()]
                    };
                    foreach (var dependency in ids)
                    {
                        if (!rows.TryGetValue(dependency, out var referenced) || referenced.Collection.Id != parent)
                            throw new ValidationException($"Missing published record for {field.InternalName}. Choose structure only.");
                        dependencies.Add(dependency);
                    }
                }
                else if (field.Type is FieldType.Lookup or FieldType.MultiLookup or FieldType.MediaReference or FieldType.PeoplePicker or FieldType.GroupPicker &&
                    !await references.IsValidReferenceAsync(field, value, siteId, actor, ct))
                    throw new ValidationException($"A value for {field.InternalName} is unavailable at the destination. Choose structure only.");
            }
            pending[id] = dependencies.Count;
            if (dependencies.Count == 0) ready.Enqueue(id);
            foreach (var dependency in dependencies)
            {
                if (!dependents.TryGetValue(dependency, out var children)) dependents[dependency] = children = [];
                children.Add(id);
            }
        }
        while (ready.TryDequeue(out var id))
        {
            plan.Ordered.Add(rows[id]);
            if (dependents.TryGetValue(id, out var children))
                foreach (var child in children)
                    if (--pending[child] == 0) ready.Enqueue(child);
        }
        if (plan.Ordered.Count != rows.Count)
            throw new ValidationException("The content has circular references. Choose structure only.");
    }
}
