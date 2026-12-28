using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IContentWebhookStore
{
    Task SaveSubscriptionAsync(ContentWebhookSubscription subscription, CancellationToken cancellationToken);
    Task<IReadOnlyList<ContentWebhookSubscription>> GetSubscriptionsAsync(Guid? siteId, CancellationToken cancellationToken);
    Task<ContentWebhookDelivery?> GetDeliveryAsync(Guid subscriptionId, Guid outboxMessageId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ContentWebhookDelivery>> GetDeliveriesAsync(Guid subscriptionId, CancellationToken cancellationToken);
    Task SaveDeliveryAsync(ContentWebhookDelivery delivery, CancellationToken cancellationToken);
}

public interface IOutboxQueueStore
{
    Task<IReadOnlyList<OutboxMessage>> GetDueAsync(DateTimeOffset nowUtc, int take, CancellationToken cancellationToken);
    Task SetStatusAsync(Guid id, string status, int retryCount, DateTimeOffset? nextAttemptUtc, CancellationToken cancellationToken);
}

public interface IContentWebhookDispatcher
{
    Task ProcessBatchAsync(CancellationToken cancellationToken);
}
