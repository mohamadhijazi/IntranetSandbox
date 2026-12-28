using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class LibraryItem
{
    public required Guid Id { get; init; }
    public required Guid LibraryId { get; init; }
    public Guid? CurrentPublishedVersionId { get; set; }
    public required Guid LatestVersionId { get; set; }
    public required ListPublishStatus PublishStatus { get; set; }
    public long RowVersion { get; set; }
    public required Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public bool HasUniquePermissions { get; set; }
    public bool LegalHold { get; set; }
}
