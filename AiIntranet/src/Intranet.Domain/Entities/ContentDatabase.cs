using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class ContentDatabase
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required DatabaseProvider Provider { get; init; }
    public required string EncryptedConnectionStringRef { get; init; }
    public required long MaxCapacityBytes { get; init; }
    public long CurrentUsedBytes { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; init; }
}
