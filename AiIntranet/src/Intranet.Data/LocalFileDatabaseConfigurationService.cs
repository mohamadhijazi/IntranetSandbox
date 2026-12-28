using System.Text.Json;
using System.Text.Json.Serialization;
using Intranet.Application.Abstractions;
using Intranet.Data.Configuration;
using Intranet.Domain.Enums;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Intranet.Data;

public sealed class LocalFileDatabaseConfigurationService : IDatabaseConfigurationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private readonly string _path;
    private volatile CoreDatabaseSettings? _current;
    public CoreDatabaseSettings? Current => _current;
    public string DataDirectory { get; }
    public bool IsDeploymentManaged { get; }

    public LocalFileDatabaseConfigurationService(IHostEnvironment environment, IOptions<DatabaseProviderOptions> options)
    {
        var deployment = options.Value;
        DataDirectory = !string.IsNullOrWhiteSpace(deployment.DataDirectory)
            ? Path.GetFullPath(deployment.DataDirectory, environment.ContentRootPath)
            : environment.IsDevelopment() || OperatingSystem.IsWindows()
                ? Path.Combine(environment.ContentRootPath, "data")
                : "/var/lib/intranet";
        _path = Path.Combine(DataDirectory, "database-config.json");
        if (!string.IsNullOrWhiteSpace(deployment.CoreConnectionString))
        {
            IsDeploymentManaged = true;
            _current = new() { Provider = deployment.Provider, ConnectionString = deployment.CoreConnectionString };
        }
        else if (File.Exists(_path))
        {
            // A damaged installation must never be treated as a fresh install.
            var saved = JsonSerializer.Deserialize<CoreDatabaseSettings>(File.ReadAllText(_path), JsonOptions);
            if (string.IsNullOrWhiteSpace(saved?.ConnectionString))
                throw new InvalidDataException("The saved core database configuration is incomplete.");
            _current = saved.ConnectionString.StartsWith("protected:", StringComparison.Ordinal)
                ? new CoreDatabaseSettings
                {
                    Provider = saved.Provider, ConfiguredUtc = saved.ConfiguredUtc,
                    ConnectionString = CreateProtector().Unprotect(saved.ConnectionString["protected:".Length..])
                }
                : saved;
        }
        else if (DataDirectory == "/var/lib/intranet" && File.Exists("/var/lib/intranet/core.db"))
        {
            // Existing Compose volumes previously used this implicit connection.
            _current = new() { Provider = DatabaseProvider.Sqlite, ConnectionString = "Data Source=/var/lib/intranet/core.db;Mode=ReadWrite" };
        }
    }

    // Bootstrap credentials have to be readable before the database key ring is available.
    private IDataProtector CreateProtector()
    {
        var keys = new DirectoryInfo(Path.Combine(DataDirectory, "bootstrap-keys"));
        if (OperatingSystem.IsWindows()) keys.Create();
        else Directory.CreateDirectory(keys.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return DataProtectionProvider.Create(keys, builder =>
        {
            builder.SetApplicationName("AI Intranet");
            if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi();
        }).CreateProtector("CoreDatabase.ConnectionString.v1");
    }

    public async Task SaveAsync(CoreDatabaseSettings settings, bool replace, CancellationToken ct)
    {
        if (IsDeploymentManaged || (!replace && Current is not null))
            throw new InvalidOperationException("The core database is already configured.");

        Directory.CreateDirectory(DataDirectory);
        var temporaryPath = Path.Combine(DataDirectory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            var saved = new CoreDatabaseSettings
            {
                Provider = settings.Provider, ConfiguredUtc = settings.ConfiguredUtc,
                ConnectionString = "protected:" + CreateProtector().Protect(settings.ConnectionString)
            };
            await using (var file = new FileStream(temporaryPath, options))
                await JsonSerializer.SerializeAsync(file, saved, JsonOptions, ct);

            File.Move(temporaryPath, _path, overwrite: replace);
            _current = settings;
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
