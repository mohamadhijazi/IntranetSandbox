using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class TemplateRecordStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : ITemplateRecordStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task SaveAsync(TemplateRecord template, CancellationToken ct)
    {
        async Task Save(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO Templates (Id, PayloadJson, CreatedUtc) VALUES (@Id, @PayloadJson, @CreatedUtc)",
                new { Id = template.Id.ToString("D"), PayloadJson = JsonSerializer.Serialize(template, JsonOptions), template.CreatedUtc }, cancellationToken: token));
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Save(token); return true; }, ct);
        else await Save(ct);
    }
    public async Task<TemplateRecord?> GetByIdAsync(Guid templateId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Templates WHERE Id = @Id", new { Id = templateId.ToString("D") }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<TemplateRecord>(payload, JsonOptions);
    }
}
