using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class RetentionPolicyStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : IRetentionPolicyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<RetentionPolicy>> GetActiveAsync(Guid? resourceId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM RetentionPolicies", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<RetentionPolicy>(row, JsonOptions))
            .OfType<RetentionPolicy>().Where(policy => policy.IsActive && (policy.TargetId is null || policy.TargetId == resourceId)).ToArray();
    }
    public async Task SaveAsync(RetentionPolicy policy, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            var id = policy.Id;
            var payload = JsonSerializer.Serialize(policy, JsonOptions);
            var updated = await connection.ExecuteAsync(new CommandDefinition($"UPDATE RetentionPolicies SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id", new { Id = id, PayloadJson = payload }, cancellationToken: token));
            if (updated == 0) await connection.ExecuteAsync(new CommandDefinition($"INSERT INTO RetentionPolicies (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)", new { Id = id, PayloadJson = payload, CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: token));
        }
        if (connections.CoreProvider == Intranet.Domain.Enums.DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }
}
