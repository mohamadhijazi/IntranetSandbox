using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class SkillDocument
{
    public required Guid Id { get; init; }
    public required SkillScope Scope { get; init; }
    public Guid? SiteId { get; init; }
    public Guid? SubsiteId { get; init; }
    public Guid? AppId { get; init; }
    public required SkillKind Kind { get; init; }
    public required string FileName { get; init; }
    public required string DraftMarkdown { get; set; }
    public string? PublishedMarkdown { get; set; }
    public SkillStatus Status { get; set; } = SkillStatus.Draft;
    public string? ApprovedByAdminId { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}
