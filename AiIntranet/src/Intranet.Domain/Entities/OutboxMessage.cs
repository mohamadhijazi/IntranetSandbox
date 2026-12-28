namespace Intranet.Domain.Entities;

public sealed class OutboxMessage
{
    public required Guid Id { get; init; }
    public required string EventType { get; init; }
    public required string AggregateId { get; init; }
    public required Guid SiteId { get; init; }
    public required string PayloadJson { get; init; }
    public required string CorrelationId { get; init; }
    public required string Status { get; init; }
    public int RetryCount { get; set; }
    public DateTimeOffset? NextAttemptUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; init; }
}
