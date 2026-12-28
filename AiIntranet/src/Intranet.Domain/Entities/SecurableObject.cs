using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class SecurableObject
{
    public required Guid Id { get; init; }
    public required SecurableObjectType Type { get; init; }
    public Guid? ParentId { get; init; }
    public required Guid SiteId { get; init; }
    public bool HasUniquePermissions { get; init; }
}
