using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed record FirstRunState(bool Complete, AuthProviderConfig? DefaultProvider, AuthProviderConfig[]? Managed = null);

public sealed class FirstRunStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<FirstRunState> ReadAsync(DbConnection connection, CancellationToken ct, DbTransaction? transaction = null)
    {
        var payloads = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM AuthProviders", transaction: transaction, cancellationToken: ct));
        var providers = payloads.Select(payload => JsonSerializer.Deserialize<AuthProviderConfig>(payload, JsonOptions))
            .OfType<AuthProviderConfig>().ToArray();
        var selected = providers.FirstOrDefault(provider => provider.IsDefault);
        // Older installations have no default flag. Never offer anonymous enrollment on a populated database.
        var complete = selected is not null || await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM Users) THEN 1 ELSE 0 END",
            transaction: transaction, cancellationToken: ct)) == 1;
        return new(complete, selected is { Enabled: true } ? selected : null, providers.Where(p => p.Managed && p.Enabled).ToArray());
    }

    public Task<bool> CreateAsync(UserEntity admin, AuthProviderConfig provider, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(token => CreateCoreAsync(admin, provider, token), ct)
            : CreateCoreAsync(admin, provider, ct);

    private async Task<bool> CreateCoreAsync(UserEntity admin, AuthProviderConfig provider, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if ((await ReadAsync(connection, ct, transaction)).Complete) return false;

        var sql = new IdentitySql(connections.CoreProvider);
        var providerData = new { Id = provider.Id.ToString("D"), PayloadJson = JsonSerializer.Serialize(provider, JsonOptions), provider.CreatedUtc };
        // Migration 003 seeds the built-in membership provider on every engine.
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE AuthProviders SET PayloadJson = {sql.Payload} WHERE Id = {sql.Id}", providerData, transaction, cancellationToken: ct));
        if (updated == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO AuthProviders (Id, PayloadJson, CreatedUtc) VALUES {sql.Values}", providerData, transaction, cancellationToken: ct));

        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO Users (Id, PayloadJson, CreatedUtc) VALUES {sql.Values}",
            new { Id = admin.Id.ToString("D"), PayloadJson = JsonSerializer.Serialize(admin, JsonOptions), admin.CreatedUtc },
            transaction, cancellationToken: ct));
        await transaction.CommitAsync(ct);
        return true;
    }
}
