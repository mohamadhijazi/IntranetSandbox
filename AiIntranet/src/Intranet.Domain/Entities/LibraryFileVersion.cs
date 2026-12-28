using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class LibraryFileVersion
{
    public required Guid Id { get; init; }
    public required Guid LibraryItemId { get; init; }
    public required int MajorVersion { get; set; }
    public required int MinorVersion { get; set; }
    public required ListPublishStatus Status { get; set; }
    public required string FileName { get; init; }
    public required string Extension { get; init; }
    public required string NormalizedMimeType { get; init; }
    public required long SizeBytes { get; init; }
    public required string Sha256 { get; set; }
    public string FolderPath { get; init; } = "/";
    public string CustomMetadataJson { get; init; } = "{}";
    public required Guid AuthorId { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset? PublishedUtc { get; set; }
    public DateTimeOffset? ScheduledPublishUtc { get; set; }
}
