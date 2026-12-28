using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class MailQueueStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : IMailQueueStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task SaveAsync(MailQueueEntry entry, CancellationToken cancellationToken) => WriteAsync(async ct =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var id = DbGuid(entry.Id);
        var payload = JsonSerializer.Serialize(entry, JsonOptions);
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE MailQueue SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
            new { Id = id, PayloadJson = payload }, cancellationToken: ct));
        if (changed == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO MailQueue (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                new { Id = id, PayloadJson = payload, entry.CreatedUtc }, cancellationToken: ct));
    }, cancellationToken);

    public async Task<MailQueueEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM MailQueue WHERE Id = @Id", new { Id = DbGuid(id) }, cancellationToken: cancellationToken));
        return payload is null ? null : JsonSerializer.Deserialize<MailQueueEntry>(payload, JsonOptions);
    }

    public async Task<IReadOnlyList<MailQueueEntry>> GetDueAsync(DateTimeOffset nowUtc, int take, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM MailQueue", cancellationToken: cancellationToken));
        return payloads.Select(payload => JsonSerializer.Deserialize<MailQueueEntry>(payload, JsonOptions)).OfType<MailQueueEntry>()
            .Where(entry => (entry.Status is "Queued" or "Retrying") && (entry.NextAttemptUtc is null || entry.NextAttemptUtc <= nowUtc))
            .OrderBy(entry => entry.CreatedUtc).Take(Math.Clamp(take, 1, 200)).ToArray();
    }

    public async Task<IReadOnlyList<MailQueueEntry>> GetRecentAsync(int take, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM MailQueue", cancellationToken: cancellationToken));
        return payloads.Select(payload => JsonSerializer.Deserialize<MailQueueEntry>(payload, JsonOptions)).OfType<MailQueueEntry>()
            .OrderByDescending(entry => entry.CreatedUtc).Take(Math.Clamp(take, 1, 1000)).ToArray();
    }

    public async Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        var entry = await GetByIdAsync(id, cancellationToken);
        if (entry is null || entry.Status is not ("Queued" or "Retrying" or "DeadLetter" or "Bounced")) return false;
        entry.Status = "Cancelled";
        entry.NextAttemptUtc = null;
        await SaveAsync(entry, cancellationToken);
        return true;
    }

    private Task WriteAsync(Func<CancellationToken, Task> action, CancellationToken ct) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? writeGate.RunAsync(async token => { await action(token); return true; }, ct)
        : action(ct);

    private object DbGuid(Guid value) => connections.CoreProvider is DatabaseProvider.Sqlite or DatabaseProvider.MySql
        ? value.ToString("D") : value;
}
