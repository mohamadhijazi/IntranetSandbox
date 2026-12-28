using System.Data.Common;
using System.Data;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class DapperOutboxStore : IOutboxStore
{
    public async Task AddAsync(DbConnection connection, DbTransaction transaction, OutboxMessage message, CancellationToken ct)
    {
        var sql = $"""
            INSERT INTO OutboxMessages
                (Id, EventType, AggregateId, SiteId, PayloadJson, CorrelationId, Status, RetryCount, NextAttemptUtc, CreatedUtc)
            VALUES
                (@Id, @EventType, @AggregateId, @SiteId, {JsonParameter.Sql(connection, "@PayloadJson")}, @CorrelationId, @Status, @RetryCount, @NextAttemptUtc, @CreatedUtc)
            """;

        var parameters = new DynamicParameters();
        parameters.Add("Id", message.Id);
        parameters.Add("EventType", message.EventType, DbType.String);
        parameters.Add("AggregateId", message.AggregateId, DbType.String);
        parameters.Add("SiteId", message.SiteId);
        parameters.Add("PayloadJson", message.PayloadJson, DbType.String);
        parameters.Add("CorrelationId", message.CorrelationId, DbType.String);
        parameters.Add("Status", message.Status, DbType.String);
        parameters.Add("RetryCount", message.RetryCount, DbType.Int32);
        parameters.Add("NextAttemptUtc", message.NextAttemptUtc, DbType.DateTimeOffset);
        parameters.Add("CreatedUtc", message.CreatedUtc, DbType.DateTimeOffset);

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            parameters,
            transaction,
            commandTimeout: 30,
            cancellationToken: ct));
    }
}
