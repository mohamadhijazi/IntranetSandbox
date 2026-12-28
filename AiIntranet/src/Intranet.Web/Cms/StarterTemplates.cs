using System.Text.Json;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Web.Cms;

public sealed record StarterTemplate(string Id, string Name, string Description, TemplatePackage Package);

public static class StarterTemplates
{
    public static readonly IReadOnlyDictionary<string, StarterTemplate> All = Build().ToDictionary(t => t.Id);

    private static FieldDefinition Field(string key, FieldType type = FieldType.SingleLineText, string? label = null) =>
        new() { InternalName = key, Label = label ?? key, Type = type, IsRequired = key == "Title" };
    private static FieldDefinition Choice(string key, params string[] options) =>
        Field(key, FieldType.Choice) with { AllowedChoicesJson = JsonSerializer.Serialize(options), DefaultValue = options[0] };

    private static IEnumerable<StarterTemplate> Build()
    {
        var results = new List<StarterTemplate>();
        var title = Field("Title");
        var body = Field("Body", FieldType.RichText);
        var due = Field("DueDate", FieldType.Date, "Due date");
        var author = Field("Author", FieldType.PeoplePicker);
        var owner = Field("Owner", FieldType.PeoplePicker);
        var start = Field("StartTime", FieldType.DateTime, "Start time");
        var end = Field("EndTime", FieldType.DateTime, "End time");
        var status = Choice("Status", "Planned", "In progress", "Blocked", "Done");
        var docs = Library("documents", "Documents", "Shared files organized by category and owner.",
            ["General", "Archive"], Field("Category"), owner);
        Library("policies", "Policies", "Policies with an owner, effective date and review schedule.",
            ["Current", "Under review"], owner, Field("Effective", FieldType.Date), Field("Review", FieldType.Date));
        Library("assets", "Media assets", "Organize photos, artwork and video with captions and credit.",
            ["Images", "Videos", "Brand"], Field("Caption"), Field("Credit"), Field("AltText", label: "Alternative text"));
        Library("contracts", "Contracts", "Track vendors, agreements and renewal dates.",
            ["Active", "Expired"], Field("Vendor"), owner, Field("Renewal", FieldType.Date));

        Add("wiki", "Wiki", "Articles with topics, parent articles and review dates.", ListViewType.Table,
            title, body, Field("Topic"), Field("ParentArticle", label: "Parent article"), Field("ReviewDate", FieldType.Date, "Review date"));
        Add("blog", "Blog", "Write posts with summaries, categories and authors.", ListViewType.Cards,
            title, Field("Summary", FieldType.MultiLineText), body, author, Field("Category"));
        Add("team-news", "Team news", "Publish team updates, highlights and department news.", ListViewType.Cards,
            title, body, Field("Department"), Field("Featured", FieldType.Boolean), author);
        Add("announcements", "Announcements", "Share time-sensitive notices, categories and pinned updates.", ListViewType.Cards,
            title, body, Field("Category"), Field("Pinned", FieldType.Boolean), Field("Expires", FieldType.Date));
        Add("events", "Events", "Track events, venues, capacity and registration links.", ListViewType.Calendar,
            title, start, end, Field("Location"), Field("Capacity", FieldType.Number), Field("Registration", FieldType.Hyperlink));
        Add("calendars", "Calendar", "Organize appointments with times, locations and recurrence notes.", ListViewType.Calendar,
            title, start, end, Field("Location"), Field("Recurrence"), owner);
        Add("discussion-boards", "Discussion board", "Organize topics and replies by thread and moderation status.", ListViewType.Table,
            title, Field("Thread"), body, author, Choice("Status", "Open", "Answered", "Closed"));
        Add("whiteboards", "Whiteboards", "Store board descriptions and drawing data as JSON.", ListViewType.Gallery,
            title, Field("Description", FieldType.MultiLineText), Field("Drawing", FieldType.JsonBlock), owner);
        Add("tasks", "Tasks", "Assign tasks, track priorities and monitor deadlines.", ListViewType.Board,
            title, owner, status, Choice("Priority", "Normal", "High", "Low"), due, Field("Notes", FieldType.MultiLineText));
        Add("projects", "Projects", "Plan projects with milestones, owners, dates and completion percentages.", ListViewType.Board,
            title, owner, status, Field("StartDate", FieldType.Date, "Start date"), due, Field("Progress", FieldType.Number) with { Min = 0, Max = 100 });
        return results;

        TemplateCollection Library(string slug, string name, string description, string[] folders, params FieldDefinition[] fields)
        {
            var collection = new TemplateCollection(Guid.NewGuid(), "Library", name, slug, description, [..fields]) { Folders = folders };
            var node = new TemplateNode(Guid.NewGuid(), null, name, slug) { Collections = [collection] };
            results.Add(new("library-" + slug, name, description, new("Library", false, [node], description)));
            return collection;
        }

        void Add(string slug, string name, string description, ListViewType view, params FieldDefinition[] fields)
        {
            var id = Guid.NewGuid();
            var list = new TemplateCollection(id, "List", name, slug, description, [..fields])
            {
                Views = [new ListView { Id = Guid.NewGuid(), ListId = id, ViewType = view,
                    VisibleFields = fields.Select(f => f.InternalName).ToArray() }]
            };
            var node = new TemplateNode(Guid.NewGuid(), null, name, slug) { Collections = [list] };
            results.Add(new("list-" + slug, name, description, new("List", false, [node], description)));
            var site = node with { Collections = [list, docs] };
            if (slug == "projects") site.Collections.Add(results.First(t => t.Id == "list-tasks").Package.Nodes[0].Collections[0]);
            results.Add(new(slug, name, description + " Includes a document library.", new("Site", false, [site], description)));
        }
    }
}
