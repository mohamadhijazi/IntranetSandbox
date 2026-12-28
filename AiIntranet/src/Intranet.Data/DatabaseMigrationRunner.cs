using System.Data;
using System.Data.Common;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class DatabaseMigrationRunner(ISqliteWriteGate sqliteWriteGate) : IDatabaseMigrationRunner
{
    public Task ApplyAsync(DbConnection connection, DatabaseProvider provider, CancellationToken ct) =>
        provider == DatabaseProvider.Sqlite
            ? sqliteWriteGate.RunAsync(async token =>
            {
                await ApplyCoreAsync(connection, provider, token);
                return true;
            }, ct)
            : ApplyCoreAsync(connection, provider, ct);

    private static async Task ApplyCoreAsync(DbConnection connection, DatabaseProvider provider, CancellationToken ct)
    {
        await AcquireMigrationLockAsync(connection, provider, ct);
        try
        {
        await EnsureMigrationTableAsync(connection, provider, ct);
        var applied = (await connection.QueryAsync<int>(new CommandDefinition(
            "SELECT Version FROM __SchemaMigrations ORDER BY Version",
            commandTimeout: 30,
            cancellationToken: ct))).ToHashSet();

        var migrationDirectory = Path.Combine(AppContext.BaseDirectory, "migrations", provider.ToString().ToLowerInvariant());
        if (!Directory.Exists(migrationDirectory))
        {
            throw new InvalidOperationException("Database migration resources are missing.");
        }

        foreach (var file in Directory.EnumerateFiles(migrationDirectory, "*.sql").Order(StringComparer.Ordinal))
        {
            var versionText = Path.GetFileName(file).Split('_', 2)[0];
            if (!int.TryParse(versionText, out var version) || applied.Contains(version))
            {
                continue;
            }

            await ApplyMigrationAsync(connection, provider, version, await File.ReadAllTextAsync(file, ct), ct);
        }

        await EnsureDefaultContentDatabaseAsync(connection, provider, ct);
        await SiteCollectionStore.SeedHomeAsync(connection, provider, ct);
        await SkillDocumentStore.SeedGlobalAsync(connection, provider, ct);
        }
        finally
        {
            await ReleaseMigrationLockAsync(connection, provider);
        }
    }

    private static async Task AcquireMigrationLockAsync(DbConnection connection, DatabaseProvider provider, CancellationToken ct)
    {
        switch (provider)
        {
            case DatabaseProvider.Postgres:
                await connection.ExecuteAsync(new CommandDefinition("SELECT pg_advisory_lock(173741197697)", commandTimeout: 75, cancellationToken: ct));
                break;
            case DatabaseProvider.MySql:
                if (await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT GET_LOCK('ai-intranet-schema-migrations', 60)", commandTimeout: 75, cancellationToken: ct)) != 1)
                    throw new InvalidOperationException("Could not acquire the database migration lock.");
                break;
            case DatabaseProvider.SqlServer:
                if (await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    "DECLARE @code int; EXEC @code = sp_getapplock @Resource = N'ai-intranet-schema-migrations', " +
                    "@LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 60000; SELECT @code;",
                    commandTimeout: 75, cancellationToken: ct)) < 0)
                    throw new InvalidOperationException("Could not acquire the database migration lock.");
                break;
        }
    }

    private static async Task ReleaseMigrationLockAsync(DbConnection connection, DatabaseProvider provider)
    {
        if (connection.State != ConnectionState.Open) return;
        var sql = provider switch
        {
            DatabaseProvider.Postgres => "SELECT pg_advisory_unlock(173741197697)",
            DatabaseProvider.MySql => "SELECT RELEASE_LOCK('ai-intranet-schema-migrations')",
            DatabaseProvider.SqlServer => "EXEC sp_releaseapplock @Resource = N'ai-intranet-schema-migrations', @LockOwner = 'Session'",
            _ => null
        };
        if (sql is not null) await connection.ExecuteAsync(new CommandDefinition(sql, commandTimeout: 15));
    }

    private static async Task EnsureMigrationTableAsync(DbConnection connection, DatabaseProvider provider, CancellationToken ct)
    {
        var sql = provider switch
        {
            DatabaseProvider.SqlServer => "IF OBJECT_ID(N'__SchemaMigrations', N'U') IS NULL CREATE TABLE [__SchemaMigrations] ([Version] INT NOT NULL PRIMARY KEY, [AppliedUtc] DATETIMEOFFSET NOT NULL)",
            DatabaseProvider.MySql => "CREATE TABLE IF NOT EXISTS `__SchemaMigrations` (`Version` INT NOT NULL PRIMARY KEY, `AppliedUtc` DATETIME(6) NOT NULL)",
            DatabaseProvider.Postgres => "CREATE TABLE IF NOT EXISTS __SchemaMigrations (Version INTEGER NOT NULL PRIMARY KEY, AppliedUtc TIMESTAMPTZ NOT NULL)",
            _ => "CREATE TABLE IF NOT EXISTS __SchemaMigrations (Version INTEGER NOT NULL PRIMARY KEY, AppliedUtc TEXT NOT NULL)"
        };
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 30;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task ApplyMigrationAsync(DbConnection connection, DatabaseProvider provider, int version, string sql, CancellationToken ct)
    {
        var statements = sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var index = 0;
        // MySQL commits DDL implicitly. Run the idempotent table definitions first,
        // then commit the seed rows and migration marker in one transaction.
        if (provider == DatabaseProvider.MySql)
        {
            while (index < statements.Length && statements[index].StartsWith("CREATE TABLE", StringComparison.OrdinalIgnoreCase))
                await connection.ExecuteAsync(new CommandDefinition(statements[index++], commandTimeout: 60, cancellationToken: ct));
        }
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandTimeout = 60;
            for (; index < statements.Length; index++)
            {
                command.CommandText = statements[index];
                await command.ExecuteNonQueryAsync(ct);
            }
        }

        var parameters = new DynamicParameters();
        parameters.Add("Version", version, DbType.Int32);
        parameters.Add("AppliedUtc", DateTimeOffset.UtcNow, DbType.DateTimeOffset);
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO __SchemaMigrations (Version, AppliedUtc) VALUES (@Version, @AppliedUtc)",
            parameters,
            transaction,
            commandTimeout: 30,
            cancellationToken: ct));
        await transaction.CommitAsync(ct);
    }

    private static async Task EnsureDefaultContentDatabaseAsync(DbConnection connection, DatabaseProvider provider, CancellationToken ct)
    {
        var id = Guid.Empty;
        var idParameter = new DynamicParameters();
        idParameter.Add("Id", id, DbType.Guid);
        var exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM ContentDatabases WHERE Id = @Id",
            idParameter,
            commandTimeout: 30,
            cancellationToken: ct));
        if (exists != 0)
        {
            return;
        }

        var parameters = new DynamicParameters();
        parameters.Add("Id", id, DbType.Guid);
        parameters.Add("Name", "Core database", DbType.String);
        parameters.Add("Provider", (int)provider, DbType.Int32);
        parameters.Add("ConnectionRef", "core-database", DbType.String);
        parameters.Add("MaxCapacityBytes", long.MaxValue, DbType.Int64);
        parameters.Add("CurrentUsedBytes", 0L, DbType.Int64);
        parameters.Add("IsDefault", true, DbType.Boolean);
        parameters.Add("IsActive", true, DbType.Boolean);
        parameters.Add("CreatedUtc", DateTimeOffset.UtcNow, DbType.DateTimeOffset);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ContentDatabases
                (Id, Name, Provider, EncryptedConnectionStringRef, MaxCapacityBytes, CurrentUsedBytes, IsDefault, IsActive, CreatedUtc)
            VALUES
                (@Id, @Name, @Provider, @ConnectionRef, @MaxCapacityBytes, @CurrentUsedBytes, @IsDefault, @IsActive, @CreatedUtc)
            """,
            parameters,
            commandTimeout: 30,
            cancellationToken: ct));
    }
}
