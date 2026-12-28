using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class DatabaseManagedAccount
{
    public required Guid Id { get; init; }
    public required string AccountName { get; init; }
    public required AccountScope AccountScope { get; init; }
    public Guid? ContentDatabaseId { get; init; }
    public required LeastPrivilegeRole LeastPrivilegeRole { get; init; }
    public required RotationStrategy RotationStrategy { get; init; }
    public required CredentialSlot ActiveSlot { get; set; }
    public required string SecretRefSlotA { get; set; }
    public required string SecretRefSlotB { get; set; }
    public int RotationIntervalDays { get; set; }
    public int GracePeriodMinutes { get; set; } = 15;
    public DateTimeOffset? LastRotatedUtc { get; set; }
    public DateTimeOffset? NextRotationDueUtc { get; set; }
    public DateTimeOffset? GracePeriodUntilUtc { get; set; }
    public CredentialSlot? GraceSlot { get; set; }
    public required ManagedAccountStatus Status { get; set; }
}
