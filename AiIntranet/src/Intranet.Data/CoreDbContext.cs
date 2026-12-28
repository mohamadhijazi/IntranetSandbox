using Dapper;
using System.Data;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class CoreDbContext(IDbConnectionFactory connectionFactory, ISqliteWriteGate sqliteWriteGate)
{
    public async Task AddErrorRecordAsync(ErrorRecord record, CancellationToken ct)
    {
        if (connectionFactory.CoreProvider == DatabaseProvider.Sqlite)
        {
            await sqliteWriteGate.RunAsync(async gateToken =>
            {
                await InsertErrorRecordAsync(record, gateToken);
                return true;
            }, ct);
            return;
        }

        await InsertErrorRecordAsync(record, ct);
    }

    public async Task<IReadOnlyList<ErrorRecord>> GetErrorRecordsAsync(string? correlationId, DateTimeOffset? from,
        DateTimeOffset? to, int page, int pageSize, CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        var conditions = new List<string>();
        var parameters = new DynamicParameters();
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            conditions.Add("CorrelationId = @correlationId");
            parameters.Add("correlationId", correlationId, DbType.String);
        }
        if (from is { } fromValue)
        {
            conditions.Add("OccurredAt >= @from");
            parameters.Add("from", fromValue, DbType.DateTimeOffset);
        }
        if (to is { } toValue)
        {
            conditions.Add("OccurredAt < @to");
            parameters.Add("to", toValue, DbType.DateTimeOffset);
        }
        var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
        const int maxPageSize = 100;
        var take = Math.Clamp(pageSize, 1, maxPageSize);
        var skip = Math.Max(page - 1, 0) * take;
        var pagination = connectionFactory.CoreProvider switch
        {
            DatabaseProvider.SqlServer => "OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY",
            _ => "LIMIT @take OFFSET @skip"
        };

        var finalSql = """
            SELECT Id, CorrelationId, Category, Severity, ExceptionType, RedactedMessage, StackFingerprint, OccurredAt
            FROM ErrorRecords
            PLACEHOLDER_WHERE
            ORDER BY OccurredAt DESC
            PLACEHOLDER_PAGINATION
            """;
        finalSql = finalSql.Replace("PLACEHOLDER_WHERE", where).Replace("PLACEHOLDER_PAGINATION", pagination);

        parameters.Add("skip", skip, DbType.Int64);
        parameters.Add("take", take, DbType.Int64);

        var records = await connection.QueryAsync<ErrorRecord>(new CommandDefinition(
            finalSql, parameters, commandTimeout: 30, cancellationToken: ct));
        return records.ToList().AsReadOnly();
    }

    private async Task InsertErrorRecordAsync(ErrorRecord record, CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        const string sql = """
            INSERT INTO ErrorRecords
                (Id, CorrelationId, Category, Severity, ExceptionType, RedactedMessage, StackFingerprint, OccurredAt)
            VALUES
                (@Id, @CorrelationId, @Category, @Severity, @ExceptionType, @RedactedMessage, @StackFingerprint, @OccurredAt)
            """;

        var parameters = new DynamicParameters();
        parameters.Add("Id", record.Id, DbType.Guid);
        parameters.Add("CorrelationId", record.CorrelationId, DbType.String);
        parameters.Add("Category", record.Category, DbType.String);
        parameters.Add("Severity", record.Severity, DbType.String);
        parameters.Add("ExceptionType", record.ExceptionType, DbType.String);
        parameters.Add("RedactedMessage", record.RedactedMessage, DbType.String);
        parameters.Add("StackFingerprint", record.StackFingerprint, DbType.String);
        parameters.Add("OccurredAt", record.OccurredAt, DbType.DateTimeOffset);

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            parameters,
            commandTimeout: 30,
            cancellationToken: ct));
    }
}
