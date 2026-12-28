using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Security;

// A scoped evaluator shares resolved permissions within one request only.
public sealed class PermissionEvaluator(ISecurityGroupStore groups, IUserAccountStore users) : IPermissionEvaluator
{
    private readonly Dictionary<Guid, UserEntity?> _users = [];
    private readonly Dictionary<Guid, HashSet<Guid>> _membership = [];
    private readonly Dictionary<(Guid, Guid), PermissionMask> _effective = [];

    public async Task<bool> AuthorizeAsync(Guid userId, Guid securableObjectId, PermissionMask permission, CancellationToken ct) =>
        (await GetMaskAsync(userId, securableObjectId, ct) & permission) == permission;

    public async Task<PermissionMask> GetMaskAsync(Guid userId, Guid objectId, CancellationToken ct)
    {
        if (_effective.TryGetValue((userId, objectId), out var cached)) return cached;
        if (!_users.TryGetValue(userId, out var user)) _users[userId] = user = await users.FindByIdAsync(userId, ct);
        if (user is not { IsActive: true }) return PermissionMask.None;
        if (user.Roles.Contains("GlobalAdmin", StringComparer.OrdinalIgnoreCase)) return PermissionLevels.Owner;
        if (!_membership.TryGetValue(userId, out var memberOf))
            _membership[userId] = memberOf = (await groups.GetUserGroupIdsAsync(userId, ct)).ToHashSet();

        var visited = new HashSet<Guid>();
        var granted = PermissionMask.None;
        Guid? site = null;
        while (visited.Add(objectId))
        {
            if (_effective.TryGetValue((userId, objectId), out granted)) break;
            var current = await groups.GetSecurableObjectAsync(objectId, ct);
            if (current is null || site.HasValue && current.SiteId != site) break;
            site = current.SiteId;
            if (!current.HasUniquePermissions && current.ParentId is Guid parent)
            {
                objectId = parent;
                continue;
            }
            if (!current.HasUniquePermissions) break;
            foreach (var entry in await groups.GetPermissionsAsync(objectId, ct))
            {
                if (!Guid.TryParse(entry.PrincipalId, out var id)) continue;
                if (entry.PrincipalType == PermissionPrincipalType.User && id == userId ||
                    entry.PrincipalType == PermissionPrincipalType.Group && memberOf.Contains(id))
                    granted |= entry.Mask;
            }
            break;
        }
        foreach (var id in visited) _effective[(userId, id)] = granted;
        return granted;
    }

    public async Task<IReadOnlySet<Guid>> FilterReadableIdsAsync(Guid userId, Guid listId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        var result = new HashSet<Guid>();
        if (!await AuthorizeAsync(userId, listId, PermissionMask.ViewPublished, ct)) return result;
        foreach (var id in itemIds)
            if (await AuthorizeAsync(userId, id, PermissionMask.ViewPublished, ct)) result.Add(id);
        return result;
    }
}
