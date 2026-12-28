using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class OutboxQueueStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : IOutboxQueueStore
{
    public async Task<IReadOnlyList<OutboxMessage>> GetDueAsync(DateTimeOffset nowUtc, int take, CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(take, 1, 200);
        var sql = connections.CoreProvider == DatabaseProvider.SqlServer
            ? "SELECT TOP (@Take) Id, EventType, AggregateId, SiteId, PayloadJson, CorrelationId, Status, RetryCount, NextAttemptUtc, CreatedUtc FROM OutboxMessages WHERE Status IN ('Pending','Retrying') AND (NextAttemptUtc IS NULL OR NextAttemptUtc <= @NowUtc) ORDER BY CreatedUtc"
            : "SELECT Id, EventType, AggregateId, SiteId, PayloadJson, CorrelationId, Status, RetryCount, NextAttemptUtc, CreatedUtc FROM OutboxMessages WHERE Status IN ('Pending','Retrying') AND (NextAttemptUtc IS NULL OR NextAttemptUtc <= @NowUtc) ORDER BY CreatedUtc LIMIT @Take";
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<OutboxMessage>(new CommandDefinition(sql,
            new { Take = limit, NowUtc = nowUtc }, cancellationToken: cancellationToken))).ToArray();
    }

    public Task SetStatusAsync(Guid id, string status, int retryCount, DateTimeOffset? nextAttemptUtc, CancellationToken cancellationToken) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await SetStatusCoreAsync(id, status, retryCount, nextAttemptUtc, token); return true; }, cancellationToken)
            : SetStatusCoreAsync(id, status, retryCount, nextAttemptUtc, cancellationToken);

    private async Task SetStatusCoreAsync(Guid id, string status, int retryCount, DateTimeOffset? nextAttemptUtc, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE OutboxMessages SET Status = @Status, RetryCount = @RetryCount, NextAttemptUtc = @NextAttemptUtc WHERE Id = @Id",
            new { Id = DbGuid(id), Status = status, RetryCount = retryCount, NextAttemptUtc = nextAttemptUtc }, cancellationToken: cancellationToken));
    }

    private object DbGuid(Guid value) => connections.CoreProvider is DatabaseProvider.Sqlite or DatabaseProvider.MySql
        ? value.ToString("D") : value;
}
