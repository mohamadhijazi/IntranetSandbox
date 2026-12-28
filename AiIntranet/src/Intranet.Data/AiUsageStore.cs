using System.Data;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Application.Exceptions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class AiUsageStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : IAiUsageService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<AiUsageRecord> ReserveAsync(Guid userId, Guid siteId, string provider, string model, long promptTokens,
        string correlationId, CancellationToken cancellationToken) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? writeGate.RunAsync(token => ReserveCoreAsync(userId, siteId, provider, model, promptTokens, correlationId, token), cancellationToken)
        : ReserveCoreAsync(userId, siteId, provider, model, promptTokens, correlationId, cancellationToken);

    private async Task<AiUsageRecord> ReserveCoreAsync(Guid userId, Guid siteId, string provider, string model,
        long promptTokens, string correlationId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var quotaJson = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM AiQuotas WHERE UserId = @UserId", new { UserId = DbGuid(userId) }, transaction, cancellationToken: cancellationToken));
        var quota = quotaJson.Select(value => JsonSerializer.Deserialize<AiQuota>(value, JsonOptions))
            .OfType<AiQuota>().Where(item => item.IsActive).OrderByDescending(item => item.Window == "Daily").FirstOrDefault()
            ?? new AiQuota { Id = Guid.Empty, UserId = userId, Window = "Daily", MaxRequests = 30, MaxTokens = 30_000, MaxCostUsd = 0m };
        var now = DateTimeOffset.UtcNow;
        var windowStart = WindowStart(quota.Window, now);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM AiUsageRecords WHERE UserId = @UserId AND CreatedUtc >= @WindowStart",
            new { UserId = DbGuid(userId), WindowStart = windowStart }, transaction, cancellationToken: cancellationToken));
        var usage = rows.Select(value => JsonSerializer.Deserialize<AiUsageRecord>(value, JsonOptions)).OfType<AiUsageRecord>().ToArray();
        var tokensUsed = usage.Sum(item => item.PromptTokens + item.CompletionTokens);
        var costUsed = usage.Sum(item => item.EstimatedCostUsd);
        if (quota.MaxRequests > 0 && usage.Length >= quota.MaxRequests ||
            quota.MaxTokens > 0 && tokensUsed + promptTokens > quota.MaxTokens ||
            quota.MaxCostUsd > 0 && costUsed >= quota.MaxCostUsd)
            throw new AiQuotaExceededException();

        var record = new AiUsageRecord
        {
            Id = Guid.NewGuid(), UserId = userId, SiteId = siteId, Provider = provider, Model = model,
            PromptTokens = Math.Max(0, promptTokens), CompletionTokens = 0, EstimatedCostUsd = 0m,
            Outcome = "Reserved", CorrelationId = correlationId, CreatedUtc = now
        };
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO AiUsageRecords (Id, UserId, CreatedUtc, PayloadJson) VALUES (@Id, @UserId, @CreatedUtc, {JsonParameter.Sql(connection, "@PayloadJson")})",
            new { Id = DbGuid(record.Id), UserId = DbGuid(record.UserId), record.CreatedUtc, PayloadJson = JsonSerializer.Serialize(record, JsonOptions) },
            transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public Task CompleteAsync(Guid usageId, long completionTokens, decimal estimatedCostUsd, string outcome, CancellationToken cancellationToken) =>
        WriteAsync(async ct =>
        {
            await using var connection = await connections.CreateCoreConnectionAsync(ct);
            var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
                "SELECT PayloadJson FROM AiUsageRecords WHERE Id = @Id", new { Id = DbGuid(usageId) }, cancellationToken: ct));
            if (payload is null) return;
            var record = JsonSerializer.Deserialize<AiUsageRecord>(payload, JsonOptions);
            if (record is null) return;
            record.CompletionTokens = Math.Max(0, completionTokens);
            record.EstimatedCostUsd = Math.Max(0m, estimatedCostUsd);
            record.Outcome = outcome;
            await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE AiUsageRecords SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
                new { Id = DbGuid(usageId), PayloadJson = JsonSerializer.Serialize(record, JsonOptions) }, cancellationToken: ct));
        }, cancellationToken);

    public Task<AiQuota> SetQuotaAsync(AiQuota quota, CancellationToken cancellationToken) => WriteAsync(async ct =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = JsonSerializer.Serialize(quota, JsonOptions);
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE AiQuotas SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE UserId = @UserId",
            new { UserId = DbGuid(quota.UserId), PayloadJson = payload }, cancellationToken: ct));
        if (changed == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO AiQuotas (Id, UserId, PayloadJson, CreatedUtc) VALUES (@Id, @UserId, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                new { Id = DbGuid(quota.Id), UserId = DbGuid(quota.UserId), PayloadJson = payload, CreatedUtc = DateTimeOffset.UtcNow }, cancellationToken: ct));
        return quota;
    }, cancellationToken);

    public Task<IReadOnlyList<AiUsageRecord>> GetUserUsageAsync(Guid userId, CancellationToken cancellationToken) => ReadUsageAsync(userId, cancellationToken);
    public Task<IReadOnlyList<AiUsageRecord>> GetAllUsageAsync(CancellationToken cancellationToken) => ReadUsageAsync(null, cancellationToken);

    private async Task<IReadOnlyList<AiUsageRecord>> ReadUsageAsync(Guid? userId, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var sql = userId is null ? "SELECT PayloadJson FROM AiUsageRecords ORDER BY CreatedUtc DESC" :
            "SELECT PayloadJson FROM AiUsageRecords WHERE UserId = @UserId ORDER BY CreatedUtc DESC";
        var rows = await connection.QueryAsync<string>(new CommandDefinition(sql,
            userId is null ? null : new { UserId = DbGuid(userId.Value) }, cancellationToken: cancellationToken));
        return rows.Select(value => JsonSerializer.Deserialize<AiUsageRecord>(value, JsonOptions)).OfType<AiUsageRecord>().Take(1000).ToArray();
    }

    private Task WriteAsync(Func<CancellationToken, Task> action, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await action(token); return true; }, ct)
            : action(ct);

    private Task<T> WriteAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite ? writeGate.RunAsync(action, ct) : action(ct);

    private static DateTimeOffset WindowStart(string window, DateTimeOffset now) => window.ToLowerInvariant() switch
    {
        "weekly" => now.AddDays(-7),
        "monthly" => new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero),
        _ => new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero)
    };

    private object DbGuid(Guid value) => connections.CoreProvider is DatabaseProvider.Sqlite or DatabaseProvider.MySql
        ? value.ToString("D") : value;
}
