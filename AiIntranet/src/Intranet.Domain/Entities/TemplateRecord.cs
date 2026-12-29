namespace Intranet.Domain.Entities;

public sealed class TemplateRecord
{
    public required Guid Id { get; init; }
    public required Guid SourceSiteId { get; init; }
    public required string Name { get; init; }
    public string Kind { get; init; } = "Site";
    public string? Description { get; init; }
    public Guid? OwnerId { get; init; }
    public Guid? ApprovedBy { get; set; }
    public bool Shared { get; init; }
    public bool IncludeContent { get; init; }
    public string Summary { get; init; } = "Site settings";
    public TemplatePreview[] Preview { get; init; } = [];
    public required long Length { get; set; }
    public required string Sha256 { get; set; }
    public DateTimeOffset CreatedUtc { get; init; }
}
