using System.Data;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class ContentDatabaseRegistry(IDbConnectionFactory connectionFactory) : IContentDatabaseRegistry
{
    public async Task<IReadOnlyList<ContentDatabase>> GetAllAsync(CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        const string sql = "SELECT Id, Name, Provider, EncryptedConnectionStringRef, MaxCapacityBytes, CurrentUsedBytes, IsDefault, IsActive, CreatedUtc FROM ContentDatabases WHERE IsActive = @IsActive";
        var databases = await connection.QueryAsync<ContentDatabase>(new CommandDefinition(sql, new { IsActive = true }, cancellationToken: ct));
        return databases.ToArray();
    }

    public async Task<ContentDatabase?> GetByIdAsync(Guid contentDatabaseId, CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        var parameters = new DynamicParameters();
        parameters.Add("Id", contentDatabaseId);
        const string sql = """
            SELECT Id, Name, Provider, EncryptedConnectionStringRef, MaxCapacityBytes, CurrentUsedBytes, IsDefault, IsActive, CreatedUtc
            FROM ContentDatabases
            WHERE Id = @Id
            """;
        return await connection.QuerySingleOrDefaultAsync<ContentDatabase>(new CommandDefinition(
            sql,
            parameters,
            commandTimeout: 30,
            cancellationToken: ct));
    }
}
