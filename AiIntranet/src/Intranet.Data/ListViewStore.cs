using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class ListViewStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : IListViewStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task SaveAsync(ListView view, CancellationToken ct)
    {
        async Task Write(CancellationToken token)
        {
            await using var connection = await connections.CreateCoreConnectionAsync(token);
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO ListViews (Id, ListId, PayloadJson, CreatedUtc) VALUES (@Id, @ListId, {_sql.Payload}, @CreatedUtc)",
                new { Id = view.Id, ListId = view.ListId, PayloadJson = JsonSerializer.Serialize(view, JsonOptions), CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: token));
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite) await gate.RunAsync(async token => { await Write(token); return true; }, ct);
        else await Write(ct);
    }
    public async Task<IReadOnlyList<ListView>> GetByListAsync(Guid listId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM ListViews WHERE ListId = @ListId", new { ListId = listId }, cancellationToken: ct));
        return payloads.Select(value => JsonSerializer.Deserialize<ListView>(value, JsonOptions)).OfType<ListView>().ToArray();
    }
}
