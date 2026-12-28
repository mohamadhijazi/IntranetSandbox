using System.Data.Common;
using System.Collections.Concurrent;
using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Intranet.Providers;

public sealed class DatabaseConnectionFactory(
    IDatabaseConfigurationService database,
    IEnumerable<IDbDialectAdapter> dialects,
    IServiceProvider serviceProvider,
    IHostEnvironment environment) : IDbConnectionFactory
{
    private volatile string? _rotatedConnectionString;
    private readonly IReadOnlyDictionary<DatabaseProvider, IDbDialectAdapter> _dialects =
        dialects.ToDictionary(dialect => dialect.Provider);
    private readonly ConcurrentDictionary<Guid, string> _contentConnectionStrings = new();
    private readonly IServiceProvider _services = serviceProvider;

    public void ResetConnections()
    {
        _rotatedConnectionString = null;
        _contentConnectionStrings.Clear();
    }

    public DatabaseProvider CoreProvider => database.Current?.Provider ?? DatabaseProvider.Sqlite;

    public Task<DbConnection> CreateCoreConnectionAsync(CancellationToken ct)
    {
        var current = database.Current
            ?? throw new InvalidOperationException("Configure the core database at /setup.");
        return OpenConnectionAsync(current.Provider, _rotatedConnectionString ?? current.ConnectionString, ct);
    }

    public async Task<DbConnection> CreateContentConnectionAsync(ContentDatabase contentDatabase, CancellationToken ct)
    {
        if (contentDatabase.IsDefault)
        {
            return await CreateCoreConnectionAsync(ct);
        }

        var connectionString = await GetContentConnectionStringAsync(contentDatabase, ct);
        return await OpenConnectionAsync(contentDatabase.Provider, connectionString, ct);
    }

    public async Task RefreshCredentialCacheAsync(Guid contentDatabaseId, CancellationToken ct)
    {
        await using var scope = _services.CreateAsyncScope();
        var registry = scope.ServiceProvider.GetRequiredService<IContentDatabaseRegistry>();
        var resolver = scope.ServiceProvider.GetRequiredService<IContentDatabaseConnectionStringResolver>();
        var contentDatabase = await registry.GetByIdAsync(contentDatabaseId, ct)
            ?? throw new InvalidOperationException("The content database was not found.");

        var newConnectionString = await resolver.RefreshAsync(contentDatabase, ct);
        if (!_dialects.TryGetValue(contentDatabase.Provider, out var dialect))
        {
            throw new InvalidOperationException("The configured database provider is not registered.");
        }

        var oldConnectionString = contentDatabase.IsDefault
            ? _rotatedConnectionString ?? database.Current?.ConnectionString
            : await GetContentConnectionStringAsync(contentDatabase, ct);
        if (!string.IsNullOrWhiteSpace(oldConnectionString))
        {
            using var oldPoolConnection = dialect.ProviderFactory.CreateConnection()
                ?? throw new InvalidOperationException("The configured database provider could not create a connection.");
            oldPoolConnection.ConnectionString = oldConnectionString;
            dialect.ClearPool(oldPoolConnection);
        }

        if (contentDatabase.IsDefault)
        {
            _rotatedConnectionString = newConnectionString;
        }
        else
        {
            _contentConnectionStrings.AddOrUpdate(contentDatabaseId, newConnectionString, (_, _) => newConnectionString);
        }
    }

    private async Task<string> GetContentConnectionStringAsync(ContentDatabase contentDatabase, CancellationToken ct)
    {
        if (_contentConnectionStrings.TryGetValue(contentDatabase.Id, out var cached))
        {
            return cached;
        }

        await using var scope = _services.CreateAsyncScope();
        var resolver = scope.ServiceProvider.GetRequiredService<IContentDatabaseConnectionStringResolver>();
        var resolved = await resolver.ResolveAsync(contentDatabase, ct);
        return _contentConnectionStrings.GetOrAdd(contentDatabase.Id, resolved);
    }

    public async Task<DbConnection> OpenConnectionAsync(DatabaseProvider provider, string connectionString, CancellationToken ct)
    {
        if (environment.IsProduction()) DatabaseSetup.RequireVerifiedTransport(provider, connectionString);
        if (!_dialects.TryGetValue(provider, out var dialect))
        {
            throw new InvalidOperationException("The configured database provider is not registered.");
        }

        var connection = dialect.ProviderFactory.CreateConnection()
            ?? throw new InvalidOperationException("The configured database provider could not create a connection.");
        try
        {
            connection.ConnectionString = connectionString;
            await connection.OpenAsync(ct);
            if (provider == DatabaseProvider.Sqlite)
            {
                await ConfigureSqliteAsync(connection, ct);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task ConfigureSqliteAsync(DbConnection connection, CancellationToken ct)
    {
        var connectionString = connection.ConnectionString ?? string.Empty;
        var isInMemory = connectionString.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase)
            || connectionString.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains("Data Source=:memory:", StringComparison.OrdinalIgnoreCase);

        foreach (var pragma in new[]
        {
            isInMemory ? null : "PRAGMA journal_mode = WAL;",
            "PRAGMA synchronous = NORMAL;",
            "PRAGMA busy_timeout = 5000;",
            "PRAGMA foreign_keys = ON;"
        })
        {
            if (pragma is null) continue;
            await using var command = connection.CreateCommand();
            command.CommandText = pragma;
            await command.ExecuteScalarAsync(ct);
        }
    }
}
