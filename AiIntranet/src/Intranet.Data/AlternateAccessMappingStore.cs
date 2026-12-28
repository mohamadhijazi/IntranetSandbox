using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class AlternateAccessMappingStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : IAlternateAccessMappingStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<AlternateAccessMapping>> GetActiveAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM AlternateAccessMappings", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<AlternateAccessMapping>(row, JsonOptions))
            .OfType<AlternateAccessMapping>().Where(mapping => mapping.IsActive).ToArray();
    }
    public async Task<AlternateAccessMapping?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM AlternateAccessMappings", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<AlternateAccessMapping>(row, JsonOptions))
            .FirstOrDefault(mapping => mapping?.Id == id);
    }
    public Task SaveAsync(AlternateAccessMapping mapping, CancellationToken ct) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? gate.RunAsync(async token => { await SaveCoreAsync(mapping, token); return true; }, ct)
        : SaveCoreAsync(mapping, ct);
    private async Task SaveCoreAsync(AlternateAccessMapping mapping, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var id = mapping.Id;
        var json = JsonSerializer.Serialize(mapping, JsonOptions);
        var updated = await connection.ExecuteAsync(new CommandDefinition($"UPDATE AlternateAccessMappings SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id", new { Id = id, PayloadJson = json }, cancellationToken: ct));
        if (updated == 0) await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO AlternateAccessMappings (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
            new { Id = id, PayloadJson = json, CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: ct));
    }
}
