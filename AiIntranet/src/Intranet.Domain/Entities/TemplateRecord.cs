namespace Intranet.Domain.Entities;

public sealed class TemplateRecord
{
    public required Guid Id { get; init; }
    public required Guid SourceSiteId { get; init; }
    public required string Name { get; init; }
    public required long Length { get; init; }
    public required string Sha256 { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
}
