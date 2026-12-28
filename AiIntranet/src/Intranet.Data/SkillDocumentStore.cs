using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class SkillDocumentStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : ISkillDocumentStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<SkillDocument>> GetAllAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM SkillFiles", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<SkillDocument>(row, JsonOptions)).OfType<SkillDocument>().ToArray();
    }
    public async Task<SkillDocument?> GetByIdAsync(Guid id, CancellationToken ct) => (await GetAllAsync(ct)).FirstOrDefault(skill => skill.Id == id);
    public Task SaveAsync(SkillDocument skill, CancellationToken ct) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? gate.RunAsync(async token => { await SaveCoreAsync(skill, token); return true; }, ct)
        : SaveCoreAsync(skill, ct);
    private async Task SaveCoreAsync(SkillDocument skill, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var id = skill.Id;
        var json = JsonSerializer.Serialize(skill, JsonOptions);
        var updated = await connection.ExecuteAsync(new CommandDefinition($"UPDATE SkillFiles SET PayloadJson = {_sql.Payload} WHERE Id = @Id", new { Id = id, PayloadJson = json }, cancellationToken: ct));
        if (updated == 0) await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO SkillFiles (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
            new { Id = id, PayloadJson = json, CreatedUtc = skill.UpdatedUtc }, cancellationToken: ct));
    }
}
