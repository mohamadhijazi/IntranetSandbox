using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class AuthProviderStore(IDbConnectionFactory connections) : IAuthProviderStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IdentitySql _sql = new(connections.CoreProvider);

    public async Task<IReadOnlyList<AuthProviderConfig>> GetProvidersAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM AuthProviders", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<AuthProviderConfig>(row, JsonOptions)).Where(p => p is not null).Select(p => p!).ToArray();
    }

    public async Task<AuthProviderConfig?> GetProviderByIdAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition($"SELECT PayloadJson FROM AuthProviders WHERE Id = {_sql.Id}", new { Id = id.ToString("D") }, cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<AuthProviderConfig>(row, JsonOptions)).FirstOrDefault(p => p is not null);
    }

    public async Task<AuthProviderConfig?> GetProviderByNameAsync(string name, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM AuthProviders", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<AuthProviderConfig>(row, JsonOptions)).FirstOrDefault(p => p is not null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<Guid> CreateProviderAsync(AuthProviderConfig provider, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO AuthProviders (Id, PayloadJson, CreatedUtc) VALUES {_sql.Values}",
            new { Id = provider.Id.ToString("D"), PayloadJson = JsonSerializer.Serialize(provider, JsonOptions), provider.CreatedUtc }, cancellationToken: ct));
        return provider.Id;
    }

    public async Task<bool> UpdateProviderAsync(AuthProviderConfig provider, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE AuthProviders SET PayloadJson = {_sql.Payload} WHERE Id = {_sql.Id}",
            new { Id = provider.Id.ToString("D"), PayloadJson = JsonSerializer.Serialize(provider, JsonOptions) }, cancellationToken: ct));
        return affected > 0;
    }

    public async Task<bool> DeleteProviderAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM AuthProviders WHERE Id = {_sql.Id}", new { Id = id.ToString("D") }, cancellationToken: ct));
        return affected > 0;
    }
}
