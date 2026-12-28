namespace Intranet.Domain.Entities;

public sealed class SearchDocument
{
    public required Guid Id { get; init; }
    public required Guid SiteId { get; init; }
    public Guid ResourceId { get; init; }
    public Guid? ParentResourceId { get; init; }
    public required string ResourceType { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    public required string PublishStatus { get; init; }
    public IReadOnlyList<string> AllowedPrincipals { get; init; } = [];
    public DateTimeOffset UpdatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
