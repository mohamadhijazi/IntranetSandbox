using System.Text.Json;
using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed record TemplatePreview(string Kind, string Name, string[] Columns);

// Portable snapshots deliberately omit access grants, users, storage settings and connections.
public sealed record TemplatePackage(string Kind, bool IncludeContent, List<TemplateNode> Nodes,
    string? Description = null, string DefaultLocale = "en-US", string EnabledLocalesJson = "[\"en-US\"]")
{
    // Keep a small preview in the catalog so browsing never reads a package's binary data.
    public TemplatePreview[] Preview() => Nodes.SelectMany(n => n.Collections.Select(c =>
        new TemplatePreview(c.Kind, n.ParentId.HasValue ? n.Title + " / " + c.Name : c.Name,
            c.Fields.Take(16).Select(f => f.Label ?? f.InternalName).ToArray()))).Take(12).ToArray();

    public string Summary()
    {
        var parts = new List<string>();
        var all = Nodes.SelectMany(n => n.Collections).ToList();
        void Count(int count, string one, string many)
        {
            if (count > 0) parts.Add($"{count} {(count == 1 ? one : many)}");
        }
        if (Kind == "Site")
        {
            Count(Nodes.Count - 1, "subsite", "subsites");
            Count(all.Count(c => c.Kind == "List"), "list", "lists");
            Count(all.Count(c => c.Kind == "Library"), "library", "libraries");
        }
        Count(all.Sum(c => c.Fields.Count), "column", "columns");
        Count(all.Sum(c => c.Folders.Length), "folder", "folders");
        Count(all.Where(c => c.Kind == "List").Sum(c => c.Items.Count), "record", "records");
        Count(all.Where(c => c.Kind == "Library").Sum(c => c.Items.Count), "file", "files");
        Count(Nodes.Sum(n => n.Pages.Count), "page", "pages");
        Count(Nodes.Sum(n => n.Apps.Count), "app", "apps");
        return parts.Count == 0 ? Kind + " settings" : string.Join(" · ", parts);
    }
}

public sealed record TemplateNode(Guid Id, Guid? ParentId, string Title, string Slug)
{
    public string? SourcePath { get; init; }
    public List<TemplateCollection> Collections { get; init; } = [];
    public List<TemplatePage> Pages { get; init; } = [];
    public List<TemplateSkill> Skills { get; init; } = [];
    public List<TemplateApp> Apps { get; init; } = [];
}

public sealed record TemplatePage(string Slug, string Title, string Body, Dictionary<string,string>? Translations);
public sealed record TemplateSkill(string Name, SkillKind Kind, string Markdown);
public sealed record TemplateApp(Guid Id, string Name, Guid LibraryId, AppFile[] Files);
public sealed record TemplateCollection(Guid Id, string Kind, string Name, string Slug, string? Description,
    List<FieldDefinition> Fields)
{
    public string[] Folders { get; init; } = [];
    public IReadOnlyList<ListView> Views { get; init; } = [];
    public List<TemplateItem> Items { get; init; } = [];
}

public sealed record TemplateItem(Guid Id, Dictionary<string,JsonElement> Values, string LocaleValuesJson = "{}",
    TemplateFile? File = null);
public sealed record TemplateFile(Guid VersionId, string Name, string Folder, long Length, string Sha256);
