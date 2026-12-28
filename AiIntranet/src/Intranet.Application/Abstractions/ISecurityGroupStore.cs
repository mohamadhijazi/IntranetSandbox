using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ISecurityGroupStore
{
    Task<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid userId, CancellationToken ct);
    Task<SecurityGroup?> GetGroupByIdAsync(Guid groupId, CancellationToken ct);
    Task<IReadOnlyList<SecurityGroup>> GetGroupsAsync(CancellationToken ct);
    Task<Guid> CreateGroupAsync(SecurityGroup group, CancellationToken ct);
    Task<bool> UpdateGroupAsync(SecurityGroup group, CancellationToken ct);
    Task<bool> DeleteGroupAsync(Guid id, CancellationToken ct);
    Task<SecurableObject?> GetSecurableObjectAsync(Guid objectId, CancellationToken ct);
    Task<IReadOnlyList<PermissionEntry>> GetPermissionsAsync(Guid securableObjectId, CancellationToken ct);
}
