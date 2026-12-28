using Intranet.Application.Abstractions;

namespace Intranet.Data;

public sealed class CoreDatabaseReadinessProbe(IDbConnectionFactory connectionFactory) : IReadinessProbe
{
    public string Name => "core-database";

    public async Task<bool> CheckAsync(CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        await command.ExecuteScalarAsync(ct);
        return true;
    }
}
