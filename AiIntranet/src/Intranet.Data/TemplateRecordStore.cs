using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class TemplateRecordStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : ITemplateRecordStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<TemplateRecord>> ListAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Templates ORDER BY CreatedUtc DESC", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<TemplateRecord>(row, JsonOptions)).OfType<TemplateRecord>().ToList();
    }

    public async Task ApproveAsync(TemplateRecord template, Guid adminId, CancellationToken ct)
    {
        template.ApprovedBy = adminId;
        async Task<int> Update(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            return await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE Templates SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
                new { template.Id, PayloadJson = JsonSerializer.Serialize(template, JsonOptions) }, cancellationToken: token));
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(Update, ct);
        else await Update(ct);
    }

    public async Task SaveAsync(TemplateRecord template, CancellationToken ct)
    {
        async Task Save(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO Templates (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                new { Id = template.Id, PayloadJson = JsonSerializer.Serialize(template, JsonOptions), template.CreatedUtc }, cancellationToken: token));
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Save(token); return true; }, ct);
        else await Save(ct);
    }
    public async Task<TemplateRecord?> GetByIdAsync(Guid templateId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Templates WHERE Id = @Id", new { Id = templateId }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<TemplateRecord>(payload, JsonOptions);
    }
}
