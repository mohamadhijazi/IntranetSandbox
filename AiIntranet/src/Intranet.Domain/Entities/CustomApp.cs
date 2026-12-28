namespace Intranet.Domain.Entities;

public sealed class CustomApp
{
    public required Guid Id { get; init; }
    public required Guid SiteId { get; init; }
    public Guid? SubsiteId { get; init; }
    public required string Name { get; set; }
    public required string DraftHtml { get; set; }
    public string? PublishedHtml { get; set; }
    public Guid? LibraryId { get; init; }
    public int Revision { get; set; }
    public int PublishedRevision { get; set; }
    public AppFile[] DraftFiles { get; set; } = [];
    public AppFile[] PublishedFiles { get; set; } = [];
    public required string Status { get; set; }
    public required Guid CreatedByUserId { get; init; }
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record AppFile(string Name, Guid ItemId, Guid VersionId);
