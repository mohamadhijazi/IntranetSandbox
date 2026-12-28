namespace Intranet.Domain.Entities;

public sealed class ContentWebhookDelivery
{
    public required Guid Id { get; init; }
    public required Guid SubscriptionId { get; init; }
    public required Guid OutboxMessageId { get; init; }
    public required string EventType { get; init; }
    public required string Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset? NextAttemptUtc { get; set; }
    public string? LastErrorCode { get; set; }
    public DateTimeOffset? DeliveredUtc { get; set; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
