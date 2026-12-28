using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class ContentWebhookStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : IContentWebhookStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task SaveSubscriptionAsync(ContentWebhookSubscription subscription, CancellationToken cancellationToken) =>
        WriteAsync(async ct =>
        {
            await using var connection = await connections.CreateCoreConnectionAsync(ct);
            var id = DbGuid(subscription.Id);
            var payload = JsonSerializer.Serialize(subscription, JsonOptions);
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE ContentWebhookSubscriptions SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
                new { Id = id, PayloadJson = payload }, cancellationToken: ct));
            if (changed == 0)
                await connection.ExecuteAsync(new CommandDefinition(
                    $"INSERT INTO ContentWebhookSubscriptions (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                    new { Id = id, PayloadJson = payload, subscription.CreatedUtc }, cancellationToken: ct));
        }, cancellationToken);

    public async Task<IReadOnlyList<ContentWebhookSubscription>> GetSubscriptionsAsync(Guid? siteId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM ContentWebhookSubscriptions", cancellationToken: cancellationToken));
        return payloads.Select(payload => JsonSerializer.Deserialize<ContentWebhookSubscription>(payload, JsonOptions))
            .OfType<ContentWebhookSubscription>().Where(subscription => siteId is null || subscription.SiteId == siteId).ToArray();
    }

    public async Task<ContentWebhookDelivery?> GetDeliveryAsync(Guid subscriptionId, Guid outboxMessageId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM ContentWebhookDeliveries", cancellationToken: cancellationToken));
        return payloads.Select(payload => JsonSerializer.Deserialize<ContentWebhookDelivery>(payload, JsonOptions))
            .FirstOrDefault(delivery => delivery is not null && delivery.SubscriptionId == subscriptionId && delivery.OutboxMessageId == outboxMessageId);
    }

    public async Task<IReadOnlyList<ContentWebhookDelivery>> GetDeliveriesAsync(Guid subscriptionId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM ContentWebhookDeliveries", cancellationToken: cancellationToken));
        return payloads.Select(payload => JsonSerializer.Deserialize<ContentWebhookDelivery>(payload, JsonOptions))
            .OfType<ContentWebhookDelivery>().Where(delivery => delivery.SubscriptionId == subscriptionId)
            .OrderByDescending(delivery => delivery.CreatedUtc).Take(500).ToArray();
    }

    public Task SaveDeliveryAsync(ContentWebhookDelivery delivery, CancellationToken cancellationToken) =>
        WriteAsync(async ct =>
        {
            await using var connection = await connections.CreateCoreConnectionAsync(ct);
            var id = DbGuid(delivery.Id);
            var payload = JsonSerializer.Serialize(delivery, JsonOptions);
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE ContentWebhookDeliveries SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
                new { Id = id, PayloadJson = payload }, cancellationToken: ct));
            if (changed == 0)
                await connection.ExecuteAsync(new CommandDefinition(
                    $"INSERT INTO ContentWebhookDeliveries (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                    new { Id = id, PayloadJson = payload, delivery.CreatedUtc }, cancellationToken: ct));
        }, cancellationToken);

    private Task WriteAsync(Func<CancellationToken, Task> action, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await action(token); return true; }, ct)
            : action(ct);

    private object DbGuid(Guid value) => connections.CoreProvider is DatabaseProvider.Sqlite or DatabaseProvider.MySql
        ? value.ToString("D") : value;
}
