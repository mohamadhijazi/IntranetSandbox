using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class PermissionEntry
{
    public required Guid Id { get; init; }
    public required Guid SecurableObjectId { get; init; }
    public required PermissionPrincipalType PrincipalType { get; init; }
    public required string PrincipalId { get; init; }
    public required PermissionMask Mask { get; init; }
}
