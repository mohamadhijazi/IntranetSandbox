using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class CrossSiteGrantStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : ICrossSiteGrantStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<CrossSiteGrant>> GetAllAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM CrossSiteGrants", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<CrossSiteGrant>(row, JsonOptions)).OfType<CrossSiteGrant>().ToArray();
    }
    public async Task<CrossSiteGrant?> GetByIdAsync(Guid grantId, CancellationToken ct) =>
        (await GetAllAsync(ct)).FirstOrDefault(grant => grant.Id == grantId);
    public Task SaveAsync(CrossSiteGrant grant, CancellationToken ct) => connections.CoreProvider == Intranet.Domain.Enums.DatabaseProvider.Sqlite
        ? writeGate.RunAsync(async token => { await SaveCoreAsync(grant, token); return true; }, ct)
        : SaveCoreAsync(grant, ct);
    private async Task SaveCoreAsync(CrossSiteGrant grant, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var id = grant.Id;
        var payload = JsonSerializer.Serialize(grant, JsonOptions);
        var updated = await connection.ExecuteAsync(new CommandDefinition($"UPDATE CrossSiteGrants SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id", new { Id = id, PayloadJson = payload }, cancellationToken: ct));
        if (updated == 0) await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO CrossSiteGrants (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
            new { Id = id, PayloadJson = payload, CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: ct));
    }
}
