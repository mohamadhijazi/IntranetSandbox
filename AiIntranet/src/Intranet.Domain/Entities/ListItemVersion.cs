using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class ListItemVersion
{
    public required Guid Id { get; init; }
    public required Guid ListItemId { get; init; }
    public required int MajorVersion { get; init; }
    public required int MinorVersion { get; init; }
    public required ListPublishStatus Status { get; set; }
    public required string FieldValuesJson { get; init; }
    public string LocaleValuesJson { get; init; } = "{}";
    public required Guid AuthorId { get; init; }
    public Guid? ReviewerId { get; set; }
    public string? ChangeNote { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset? PublishedUtc { get; set; }
}
