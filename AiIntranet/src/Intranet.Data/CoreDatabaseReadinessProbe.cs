using Intranet.Application.Abstractions;

namespace Intranet.Data;

public sealed class CoreDatabaseReadinessProbe(IDbConnectionFactory connectionFactory) : IReadinessProbe
{
    public string Name => "core-database";

    public async Task<bool> CheckAsync(CancellationToken ct)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "migrations",
            connectionFactory.CoreProvider.ToString().ToLowerInvariant());
        if (!Directory.Exists(directory)) return false;
        var expected = Directory.EnumerateFiles(directory, "*.sql")
            .Select(path => Path.GetFileName(path).Split('_', 2)[0])
            .Select(value => int.TryParse(value, out var version) ? version : -1)
            .Order().ToArray();
        if (expected.Length == 0 || expected.Contains(-1)) return false;
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Version FROM __SchemaMigrations ORDER BY Version";
        await using var reader = await command.ExecuteReaderAsync(ct);
        var applied = new List<int>();
        while (await reader.ReadAsync(ct)) applied.Add(reader.GetInt32(0));
        return expected.SequenceEqual(applied);
    }
}
