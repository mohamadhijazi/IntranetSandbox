namespace Intranet.Domain.Entities;

public sealed record PageRevision(int Version, string Title, string Body, Guid AuthorId, DateTimeOffset UpdatedUtc,
    Dictionary<string, string>? LocalizedBodies, bool Published);

public sealed record CmsPage(Guid Id, Guid SiteId, Guid ScopeId, string Slug, List<PageRevision> Versions)
{
    public PageRevision? Visible(bool preview) => preview ? Versions.LastOrDefault() : Versions.LastOrDefault(v => v.Published);
}
