using Intranet.Domain.Enums;

namespace Intranet.Data.Configuration;

public sealed class DatabaseProviderOptions
{
    public const string SectionName = "Database";

    public DatabaseProvider Provider { get; set; } = DatabaseProvider.Sqlite;
    public string? DataDirectory { get; set; }

    // Supply connection strings through deployment configuration or a secret resolver, never appsettings files.
    public string? CoreConnectionString { get; set; }

    // Secret reference resolves to the dedicated privileged rotation connection string.
    public string? RotationAdminSecretRef { get; set; }

    public int CommandTimeoutSeconds { get; set; } = 30;
}
