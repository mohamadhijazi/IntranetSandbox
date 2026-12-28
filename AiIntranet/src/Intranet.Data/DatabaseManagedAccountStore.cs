using System.Data;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

/// <summary>Persists account metadata only. Passwords and leases remain behind ISecretProvider.</summary>
public sealed class DatabaseManagedAccountStore(
    IDbConnectionFactory connections,
    ISqliteWriteGate writeGate) : IManagedAccountStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<DatabaseManagedAccount?> GetByIdAsync(Guid accountId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM DatabaseManagedAccounts WHERE Id = @Id",
            new { Id = accountId }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<DatabaseManagedAccount>(payload, JsonOptions);
    }

    public async Task<IReadOnlyList<DatabaseManagedAccount>> GetExpiredGraceAccountsAsync(DateTimeOffset nowUtc, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM DatabaseManagedAccounts",
            cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<DatabaseManagedAccount>(row, JsonOptions))
            .Where(account => account is { Status: ManagedAccountStatus.GraceCleanupPending, GracePeriodUntilUtc: not null }
                && account.GracePeriodUntilUtc <= nowUtc)
            .Cast<DatabaseManagedAccount>().ToArray();
    }

    public async Task<IReadOnlyList<DatabaseManagedAccount>> GetDueAccountsAsync(DateTimeOffset nowUtc, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM DatabaseManagedAccounts", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<DatabaseManagedAccount>(row, JsonOptions))
            .Where(account => account is { Status: ManagedAccountStatus.Active, NextRotationDueUtc: not null }
                && account.NextRotationDueUtc <= nowUtc)
            .Cast<DatabaseManagedAccount>().ToArray();
    }

    public Task UpdateAsync(DatabaseManagedAccount account, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await SaveAsync(account, token); return true; }, ct)
            : SaveAsync(account, ct);

    private async Task SaveAsync(DatabaseManagedAccount account, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(account, JsonOptions);
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE DatabaseManagedAccounts SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
            new { Id = account.Id, PayloadJson = payload }, cancellationToken: ct));
        if (changed == 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO DatabaseManagedAccounts (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                new { Id = account.Id, PayloadJson = payload, CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: ct));
        }
    }
}
