using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class SecurityGroup
{
    public required Guid Id { get; init; }
    public required string Name { get; set; }
    public required GroupType Type { get; init; }
    public Guid? SiteId { get; set; }
    public bool IsSystemGroup { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
}
