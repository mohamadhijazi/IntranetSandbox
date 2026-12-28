using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class RetentionPolicy
{
    public required Guid Id { get; init; }
    public required RetentionTargetType TargetType { get; init; }
    public Guid? TargetId { get; init; }
    public int AgeDays { get; init; }
    public required RetentionAction Action { get; init; }
    public bool LegalHold { get; set; }
    public bool IsActive { get; set; } = true;
}
