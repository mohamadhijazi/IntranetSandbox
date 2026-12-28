using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class ScheduledJobStore(IDbConnectionFactory connections, ISqliteWriteGate gate)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private string Value(string property) => connections.CoreProvider switch
    {
        DatabaseProvider.Postgres => $"(PayloadJson ->> '{property}')",
        DatabaseProvider.SqlServer => $"JSON_VALUE(PayloadJson, '$.{property}')",
        DatabaseProvider.MySql => $"NULLIF(JSON_UNQUOTE(JSON_EXTRACT(PayloadJson, '$.{property}')), 'null')",
        _ => $"json_extract(PayloadJson, '$.{property}')"
    };

    private string Number(string property) =>
        $"CAST({Value(property)} AS {(connections.CoreProvider == DatabaseProvider.MySql ? "SIGNED" : "BIGINT")})";

    public async Task<Guid[]> DueAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        var wake = Number("wakeAt");
        var query = $"SELECT Id FROM ScheduledJobs WHERE {wake} <= @Now ORDER BY {wake}, Id";
        return (await db.QueryAsync<Guid>(new CommandDefinition(query, new { Now = now.ToUnixTimeMilliseconds() }, cancellationToken: ct))).ToArray();
    }

    public async Task<ScheduledJob[]> ListAsync(Guid? site, Guid? owner, Guid? app, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        var query = "SELECT PayloadJson FROM ScheduledJobs WHERE 1=1";
        if (site.HasValue) query += $" AND {Value("siteId")} = @Site";
        if (owner.HasValue) query += $" AND {Value("createdByUserId")} = @Owner";
        if (app.HasValue) query += $" AND {Value("appId")} = @App";
        var rows = await db.QueryAsync<string>(new CommandDefinition(query + " ORDER BY CreatedUtc DESC",
            new { Site = site?.ToString("D"), Owner = owner?.ToString("D"), App = app?.ToString("D") }, cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<ScheduledJob>(row, Json)!).ToArray();
    }

    public async Task<ScheduledJob?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        var row = await db.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM ScheduledJobs WHERE Id = @Id", new { Id = id }, cancellationToken: ct));
        return row is null ? null : JsonSerializer.Deserialize<ScheduledJob>(row, Json);
    }

    public Task<bool> InsertAsync(ScheduledJob job, CancellationToken ct) => WriteAsync(async token =>
    {
        await using var db = await connections.CreateCoreConnectionAsync(token);
        return await db.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO ScheduledJobs (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(db, "@Payload")}, @CreatedUtc)",
            new { job.Id, Payload = JsonSerializer.Serialize(job, Json), job.CreatedUtc }, cancellationToken: token)) == 1;
    }, ct);

    // A single conditional write arbitrates API commands, scheduler claims and run completion.
    public Task<bool> ChangeAsync(ScheduledJob job, bool delete, CancellationToken ct) => WriteAsync(async token =>
    {
        await using var db = await connections.CreateCoreConnectionAsync(token);
        var sql = delete ? "DELETE FROM ScheduledJobs" : $"UPDATE ScheduledJobs SET PayloadJson = {JsonParameter.Sql(db, "@Payload")}";
        return await db.ExecuteAsync(new CommandDefinition(sql + $" WHERE Id = @Id AND {Number("revision")} = @Revision",
            new { job.Id, job.Revision, Payload = JsonSerializer.Serialize(job with { Revision = job.Revision + 1 }, Json) },
            cancellationToken: token)) == 1;
    }, ct);

    private Task<bool> WriteAsync(Func<CancellationToken, Task<bool>> write, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite ? gate.RunAsync(write, ct) : write(ct);
}
