using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class JobLockStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : IJobLockStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<bool> TryAcquireAsync(string jobId, string owner, DateTimeOffset nowUtc,
        DateTimeOffset leaseUntilUtc, CancellationToken cancellationToken) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(token => TryAcquireCoreAsync(jobId, owner, nowUtc, leaseUntilUtc, token), cancellationToken)
            : TryAcquireCoreAsync(jobId, owner, nowUtc, leaseUntilUtc, cancellationToken);

    public Task ReleaseAsync(string jobId, string owner, CancellationToken cancellationToken) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await ReleaseCoreAsync(jobId, owner, token); return true; }, cancellationToken)
            : ReleaseCoreAsync(jobId, owner, cancellationToken);

    private async Task<bool> TryAcquireCoreAsync(string jobId, string owner, DateTimeOffset nowUtc,
        DateTimeOffset leaseUntilUtc, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var existing = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
                "SELECT PayloadJson FROM JobLocks WHERE Id = @Id", new { Id = Key(jobId) }, transaction, cancellationToken: cancellationToken));
            var next = JsonSerializer.Serialize(new LeaseState(owner, leaseUntilUtc), JsonOptions);
            if (existing is null)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    $"INSERT INTO JobLocks (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                    new { Id = Key(jobId), PayloadJson = next, CreatedUtc = nowUtc }, transaction, cancellationToken: cancellationToken));
                await transaction.CommitAsync(cancellationToken);
                return true;
            }

            var state = JsonSerializer.Deserialize<LeaseState>(existing, JsonOptions);
            if (state is not null && state.LeaseUntilUtc > nowUtc && !string.Equals(state.Owner, owner, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return false;
            }
            var changed = await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE JobLocks SET PayloadJson = {JsonParameter.Sql(connection, "@Next")} WHERE Id = @Id AND PayloadJson = {JsonParameter.Sql(connection, "@Existing")}",
                new { Id = Key(jobId), Existing = existing, Next = next }, transaction, cancellationToken: cancellationToken));
            await transaction.CommitAsync(cancellationToken);
            return changed == 1;
        }
        catch (DbException)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return false;
        }
    }

    private async Task ReleaseCoreAsync(string jobId, string owner, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var existing = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM JobLocks WHERE Id = @Id", new { Id = Key(jobId) }, transaction, cancellationToken: cancellationToken));
        if (existing is not null && JsonSerializer.Deserialize<LeaseState>(existing, JsonOptions) is { } lease &&
            string.Equals(lease.Owner, owner, StringComparison.Ordinal))
        {
            var released = JsonSerializer.Serialize(new LeaseState(owner, DateTimeOffset.MinValue), JsonOptions);
            await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE JobLocks SET PayloadJson = {JsonParameter.Sql(connection, "@Next")} WHERE Id = @Id AND PayloadJson = {JsonParameter.Sql(connection, "@Existing")}",
                new { Id = Key(jobId), Existing = existing, Next = released }, transaction, cancellationToken: cancellationToken));
        }
        await transaction.CommitAsync(cancellationToken);
    }

    // Keep existing SQLite keys. Other engines use GUID columns even for named system jobs.
    private object Key(string name) => connections.CoreProvider == DatabaseProvider.Sqlite ? name
        : Guid.TryParse(name, out var id) ? id
        : new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name)).AsSpan(0, 16));

    private sealed record LeaseState(string Owner, DateTimeOffset LeaseUntilUtc);
}
