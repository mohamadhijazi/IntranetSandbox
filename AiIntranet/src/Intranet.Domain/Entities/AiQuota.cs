namespace Intranet.Domain.Entities;

public sealed class AiQuota
{
    public required Guid Id { get; init; }
    public required Guid UserId { get; init; }
    public required string Window { get; init; } = "Daily";
    public int MaxRequests { get; init; }
    public long MaxTokens { get; init; }
    public decimal MaxCostUsd { get; init; }
    public bool IsActive { get; init; } = true;
}
