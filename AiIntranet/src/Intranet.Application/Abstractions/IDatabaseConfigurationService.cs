using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public sealed class CoreDatabaseSettings
{
    public required DatabaseProvider Provider { get; init; }
    public required string ConnectionString { get; init; }
    public DateTimeOffset ConfiguredUtc { get; init; } = DateTimeOffset.UtcNow;
}

public interface IDatabaseConfigurationService
{
    CoreDatabaseSettings? Current { get; }
    bool IsDeploymentManaged { get; }
    string DataDirectory { get; }
    Task SaveAsync(CoreDatabaseSettings settings, bool replace, CancellationToken ct);
}
