using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class QuotaPolicyStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : IQuotaPolicyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<QuotaPolicy?> GetForResourceAsync(Guid resourceId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Quotas", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<QuotaPolicy>(row, JsonOptions)).FirstOrDefault(policy => policy?.ResourceId == resourceId);
    }
    public async Task SaveAsync(QuotaPolicy policy, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            var id = policy.Id;
            var payload = JsonSerializer.Serialize(policy, JsonOptions);
            var updated = await connection.ExecuteAsync(new CommandDefinition($"UPDATE Quotas SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id", new { Id = id, PayloadJson = payload }, cancellationToken: token));
            if (updated == 0) await connection.ExecuteAsync(new CommandDefinition($"INSERT INTO Quotas (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)", new { Id = id, PayloadJson = payload, CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: token));
        }
        if (connections.CoreProvider == Intranet.Domain.Enums.DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }
}
