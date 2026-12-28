namespace Intranet.Domain.Entities;

public sealed class AiUsageRecord
{
    public required Guid Id { get; init; }
    public required Guid UserId { get; init; }
    public required Guid SiteId { get; init; }
    public required string Provider { get; init; }
    public required string Model { get; init; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public required string Outcome { get; set; }
    public required string CorrelationId { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
