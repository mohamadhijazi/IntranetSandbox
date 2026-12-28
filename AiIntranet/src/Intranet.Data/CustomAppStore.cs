using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class CustomAppStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : ICustomAppStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<CustomApp>> GetBySiteAsync(Guid siteId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM CustomApps", cancellationToken: cancellationToken));
        return rows.Select(Deserialize).OfType<CustomApp>().Where(app => app.SiteId == siteId).ToArray();
    }

    public async Task<CustomApp?> GetByIdAsync(Guid appId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT PayloadJson FROM CustomApps WHERE Id = @Id",
            new { Id = appId }, cancellationToken: cancellationToken));
        return row is null ? null : Deserialize(row);
    }

    public Task SaveAsync(CustomApp app, CancellationToken cancellationToken) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? writeGate.RunAsync(async token => { await SaveCoreAsync(app, token); return true; }, cancellationToken)
        : SaveCoreAsync(app, cancellationToken);

    private async Task SaveCoreAsync(CustomApp app, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var id = app.Id;
        var payload = JsonSerializer.Serialize(app, JsonOptions);
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE CustomApps SET PayloadJson = {_sql.Payload} WHERE Id = @Id",
            new { Id = id, PayloadJson = payload }, cancellationToken: cancellationToken));
        if (changed == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO CustomApps (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
                new { Id = id, PayloadJson = payload, CreatedUtc = app.UpdatedUtc }, cancellationToken: cancellationToken));
    }

    private static CustomApp? Deserialize(string value) => JsonSerializer.Deserialize<CustomApp>(value, JsonOptions);
}
