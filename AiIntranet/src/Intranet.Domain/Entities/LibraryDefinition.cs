namespace Intranet.Domain.Entities;

public sealed class LibraryDefinition
{
    public required Guid Id { get; init; }
    public required Guid SiteId { get; init; }
    public Guid? SubsiteId { get; init; }
    public List<FieldDefinition> Fields { get; init; } = [];
    public required Guid ContentDatabaseId { get; init; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public required string Slug { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
