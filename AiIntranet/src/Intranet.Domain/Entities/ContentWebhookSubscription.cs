namespace Intranet.Domain.Entities;

public sealed class ContentWebhookSubscription
{
    public required Guid Id { get; init; }
    public required Guid SiteId { get; init; }
    public Guid? ListId { get; init; }
    public Guid? LibraryId { get; init; }
    public required string TargetUrl { get; init; }
    public required IReadOnlyList<string> EventFilters { get; init; }
    public required string SecretRef { get; init; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
