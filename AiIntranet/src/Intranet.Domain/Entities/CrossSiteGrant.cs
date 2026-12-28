using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class CrossSiteGrant
{
    public required Guid Id { get; init; }
    public required Guid SourceSiteId { get; init; }
    public required Guid TargetSiteId { get; init; }
    public required CrossSiteResourceType TargetResourceType { get; init; }
    public Guid? TargetResourceId { get; init; }
    public required CrossSiteAction AllowedActions { get; init; }
    public required string PrincipalId { get; init; }
    public required string RequestedByUserId { get; init; }
    public string? ApprovedByAdminId { get; set; }
    public required string BusinessJustification { get; init; }
    public required DateTimeOffset StartsUtc { get; init; }
    public required DateTimeOffset ExpiresUtc { get; init; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public bool IsActive { get; set; }
}
