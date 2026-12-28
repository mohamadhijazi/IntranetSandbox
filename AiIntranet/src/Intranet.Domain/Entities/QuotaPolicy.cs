using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class QuotaPolicy
{
    public required Guid Id { get; init; }
    public required QuotaTargetType TargetType { get; init; }
    public required Guid ResourceId { get; init; }
    public long MaxStorageBytes { get; init; }
    public long MaxItemCount { get; init; }
    public long MaxFileSizeBytes { get; init; }
    public long MaxFileCount { get; init; }
    public long MaxVersionCount { get; init; }
    public int WarningThresholdPercent { get; init; } = 80;
}
