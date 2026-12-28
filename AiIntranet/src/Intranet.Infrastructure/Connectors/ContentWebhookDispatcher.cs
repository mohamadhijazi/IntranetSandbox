using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Infrastructure.Connectors;

public sealed class ContentWebhookDispatcher(
    IOutboxQueueStore outbox,
    IContentWebhookStore webhooks,
    ISecretProvider secrets,
    SsrfGuard ssrf,
    IHttpClientFactory clients) : IContentWebhookDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const int MaxAttempts = 10;
    private static readonly HashSet<string> AllowedEvents = new(StringComparer.Ordinal)
    {
        "content.draft.created", "content.draft.updated", "content.published", "content.unpublished",
        "content.archived", "content.deleted", "media.updated", "schema.updated"
    };

    public async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        foreach (var message in await outbox.GetDueAsync(DateTimeOffset.UtcNow, 50, cancellationToken))
        {
            var retry = false;
            foreach (var subscription in await webhooks.GetSubscriptionsAsync(message.SiteId, cancellationToken))
            {
                if (!subscription.IsActive || !AllowedEvents.Contains(message.EventType) || !subscription.EventFilters.Contains(message.EventType, StringComparer.Ordinal)) continue;
                if (!ScopeMatches(subscription, message)) continue;
                var delivery = await webhooks.GetDeliveryAsync(subscription.Id, message.Id, cancellationToken) ?? new ContentWebhookDelivery
                {
                    Id = DeliveryId(subscription.Id, message.Id), SubscriptionId = subscription.Id,
                    OutboxMessageId = message.Id, EventType = message.EventType, Status = "Queued", CreatedUtc = DateTimeOffset.UtcNow
                };
                if (delivery.Status == "Delivered") continue;
                if (delivery.NextAttemptUtc is { } due && due > DateTimeOffset.UtcNow) { retry = true; continue; }
                if (delivery.AttemptCount >= MaxAttempts) { delivery.Status = "DeadLetter"; await webhooks.SaveDeliveryAsync(delivery, cancellationToken); retry = true; continue; }

                delivery.Status = "Sending";
                delivery.AttemptCount++;
                delivery.LastErrorCode = null;
                await webhooks.SaveDeliveryAsync(delivery, cancellationToken);
                try
                {
                    if (!Uri.TryCreate(subscription.TargetUrl, UriKind.Absolute, out var target)) throw new InvalidOperationException();
                    await ssrf.ResolvePublicAddressesAsync(target, cancellationToken);
                    var body = CreateBody(message);
                    var secret = await secrets.GetSecretAsync(subscription.SecretRef, cancellationToken);
                    var keyBytes = Encoding.UTF8.GetBytes(secret);
                    string signature;
                    try { signature = WebhookSignature.Create(Encoding.UTF8.GetBytes(body), keyBytes, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
                    finally { CryptographicOperations.ZeroMemory(keyBytes); }
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(10));
                    using var request = new HttpRequestMessage(HttpMethod.Post, target)
                    {
                        Content = new StringContent(body, Encoding.UTF8, "application/json")
                    };
                    request.Headers.TryAddWithoutValidation("X-Intranet-Signature", signature);
                    request.Headers.TryAddWithoutValidation("X-Intranet-Event", message.EventType);
                    request.Headers.TryAddWithoutValidation("X-Idempotency-Key", message.Id.ToString("D"));
                    request.Headers.TryAddWithoutValidation("X-Correlation-Id", message.CorrelationId);
                    using var response = await clients.CreateClient("SafeOutbound").SendAsync(request, timeout.Token);
                    if (!response.IsSuccessStatusCode) throw new HttpRequestException("Webhook delivery was rejected.");
                    delivery.Status = "Delivered";
                    delivery.DeliveredUtc = DateTimeOffset.UtcNow;
                    delivery.NextAttemptUtc = null;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch
                {
                    delivery.Status = delivery.AttemptCount >= MaxAttempts ? "DeadLetter" : "Retrying";
                    delivery.LastErrorCode = "DELIVERY_FAILED";
                    delivery.NextAttemptUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Min(3600, Math.Pow(2, delivery.AttemptCount)));
                    retry = true;
                }
                await webhooks.SaveDeliveryAsync(delivery, cancellationToken);
            }
            message.RetryCount++;
            if (retry && message.RetryCount < MaxAttempts)
                await outbox.SetStatusAsync(message.Id, "Retrying", message.RetryCount,
                    DateTimeOffset.UtcNow.AddSeconds(Math.Min(3600, Math.Pow(2, message.RetryCount))), cancellationToken);
            else
                await outbox.SetStatusAsync(message.Id, retry ? "DeadLetter" : "Processed", message.RetryCount, null, cancellationToken);
        }
    }

    private static string CreateBody(OutboxMessage message)
    {
        using var payload = JsonDocument.Parse(message.PayloadJson);
        return JsonSerializer.Serialize(new
        {
            eventId = message.Id, eventType = message.EventType, siteId = message.SiteId,
            aggregateId = message.AggregateId, occurredUtc = message.CreatedUtc,
            data = payload.RootElement.Clone()
        }, JsonOptions);
    }

    private static bool ScopeMatches(ContentWebhookSubscription subscription, OutboxMessage message)
    {
        if (subscription.ListId is null && subscription.LibraryId is null) return true;
        try
        {
            using var payload = JsonDocument.Parse(message.PayloadJson);
            if (subscription.ListId is { } listId && payload.RootElement.TryGetProperty("listId", out var actualList) && actualList.ToString() == listId.ToString("D")) return true;
            if (subscription.LibraryId is { } libraryId && payload.RootElement.TryGetProperty("libraryId", out var actualLibrary) && actualLibrary.ToString() == libraryId.ToString("D")) return true;
            return false;
        }
        catch (JsonException) { return false; }
    }

    private static Guid DeliveryId(Guid subscriptionId, Guid messageId)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{subscriptionId:D}:{messageId:D}"));
        return new Guid(digest.AsSpan(0, 16));
    }
}
