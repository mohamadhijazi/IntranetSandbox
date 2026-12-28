namespace Intranet.Domain.Entities;

public sealed class ListDefinition
{
    public required Guid Id { get; init; }
    public required Guid SiteId { get; init; }
    public Guid? SubsiteId { get; init; }
    public string Slug { get; set; } = "";
    public required Guid ContentDatabaseId { get; init; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public required string TableName { get; init; }
    public List<FieldDefinition> Fields { get; init; } = [];
    public int SchemaVersion { get; set; }
    public List<string> RetiredKeys { get; init; } = [];
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
