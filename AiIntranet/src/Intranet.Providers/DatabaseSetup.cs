using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace Intranet.Providers;

public static class DatabaseSetup
{
    public static CoreDatabaseSettings Prepare(string name, string connectionString, string dataDirectory)
    {
        if (!Enum.GetNames<DatabaseProvider>().Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new ValidationException("Select a supported database provider.");
        if (string.IsNullOrWhiteSpace(connectionString) || connectionString.Length > 8192)
            throw new ValidationException("Enter a database file name or connection string.");

        var provider = Enum.Parse<DatabaseProvider>(name, ignoreCase: true);
        var value = connectionString.Trim();
        var valid = provider switch
        {
            DatabaseProvider.Postgres => new NpgsqlConnectionStringBuilder(value) is { Host.Length: > 0, Database.Length: > 0 },
            DatabaseProvider.SqlServer => new SqlConnectionStringBuilder(value) is { DataSource.Length: > 0, InitialCatalog.Length: > 0, AttachDBFilename.Length: 0 },
            DatabaseProvider.MySql => new MySqlConnectionStringBuilder(value) is { Server.Length: > 0, Database.Length: > 0 },
            DatabaseProvider.Sqlite => true,
            _ => false
        };
        if (!valid) throw new ValidationException("Include the server and database name in the connection string.");

        if (provider == DatabaseProvider.Sqlite)
        {
            var sqlite = value.Contains('=') ? new SqliteConnectionStringBuilder(value) : new SqliteConnectionStringBuilder { DataSource = value };
            var file = sqlite.DataSource.Replace('\\', '/');
            if (file.StartsWith("./data/", StringComparison.OrdinalIgnoreCase)) file = file[7..];
            if (sqlite.Mode is SqliteOpenMode.Memory or SqliteOpenMode.ReadOnly ||
                !Regex.IsMatch(file, @"\A[\p{L}\p{N}_-][\p{L}\p{N}_. -]{0,120}\.(db|sqlite|sqlite3)\z", RegexOptions.IgnoreCase))
                throw new ValidationException("Choose a persistent SQLite file such as intranet.db in the application data folder.");
            Directory.CreateDirectory(dataDirectory);
            sqlite.DataSource = Path.Combine(dataDirectory, file);
            value = sqlite.ConnectionString;
        }
        return new CoreDatabaseSettings { Provider = provider, ConnectionString = value };
    }

    // Once installed, a missing SQLite file must not silently create a new, empty installation.
    public static CoreDatabaseSettings ForRuntime(CoreDatabaseSettings settings)
    {
        if (settings.Provider != DatabaseProvider.Sqlite) return settings;
        var sqlite = new SqliteConnectionStringBuilder(settings.ConnectionString) { Mode = SqliteOpenMode.ReadWrite };
        return new CoreDatabaseSettings { Provider = settings.Provider, ConnectionString = sqlite.ConnectionString };
    }

    public static void RequireVerifiedTransport(DatabaseProvider provider, string connectionString)
    {
        switch (provider)
        {
            case DatabaseProvider.Postgres:
                if (new NpgsqlConnectionStringBuilder(connectionString).SslMode != SslMode.VerifyFull)
                    throw new ValidationException("Production PostgreSQL connections require SSL Mode=VerifyFull.");
                break;
            case DatabaseProvider.MySql:
                if (new MySqlConnectionStringBuilder(connectionString).SslMode != MySqlSslMode.VerifyFull)
                    throw new ValidationException("Production MySQL connections require SslMode=VerifyFull.");
                break;
            case DatabaseProvider.SqlServer:
                var sql = new SqlConnectionStringBuilder(connectionString);
                if (sql.TrustServerCertificate || sql.Encrypt.ToString() is not ("Mandatory" or "Strict"))
                    throw new ValidationException("Production SQL Server connections require Encrypt=Mandatory or Strict and TrustServerCertificate=False.");
                break;
        }
    }
}
