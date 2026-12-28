namespace Intranet.Domain.Entities;

public sealed class Subsite
{
    public required Guid Id { get; init; }
    public required Guid SiteCollectionId { get; init; }
    public Guid? ParentSubsiteId { get; init; }
    public required string Slug { get; init; }
    public required string Title { get; init; }
    public bool InheritPermissions { get; init; } = true;
}
