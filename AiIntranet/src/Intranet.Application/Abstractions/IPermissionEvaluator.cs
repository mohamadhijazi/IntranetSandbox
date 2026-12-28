using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public interface IPermissionEvaluator
{
    async Task<PermissionMask> GetMaskAsync(Guid userId, Guid objectId, CancellationToken ct)
    {
        var result = PermissionMask.None;
        foreach (var mask in Enum.GetValues<PermissionMask>())
            if (await AuthorizeAsync(userId, objectId, mask, ct)) result |= mask;
        return result;
    }
    Task<bool> AuthorizeAsync(Guid userId, Guid securableObjectId, PermissionMask permission, CancellationToken ct);
    Task<IReadOnlySet<Guid>> FilterReadableIdsAsync(Guid userId, Guid listId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct);
}
