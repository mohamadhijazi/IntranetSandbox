using Intranet.Application.Abstractions;
using Intranet.Application.Exceptions;

namespace Intranet.Security;

public sealed class QuotaEnforcementService(IQuotaPolicyStore policies) : IQuotaEnforcementService
{
    public async Task EnsureWithinQuotaAsync(Guid resourceId, long currentStorageBytes, long currentItemCount,
        long currentFileCount, long currentVersionCount, long requestedBytes, bool addingItem,
        bool addingFile, bool addingVersion, CancellationToken ct)
    {
        var policy = await policies.GetForResourceAsync(resourceId, ct);
        if (policy is null) return;
        Check("storage", policy.MaxStorageBytes, currentStorageBytes, requestedBytes, false);
        if (addingItem) Check("item-count", policy.MaxItemCount, currentItemCount, 1, false);
        if (addingFile)
        {
            Check("file-size", policy.MaxFileSizeBytes, 0, requestedBytes, true);
            Check("file-count", policy.MaxFileCount, currentFileCount, 1, false);
        }
        if (addingVersion) Check("version-count", policy.MaxVersionCount, currentVersionCount, 1, false);
    }

    private static void Check(string name, long limit, long used, long requested, bool fileSize)
    {
        if (limit > 0 && (requested > limit || used > limit - requested))
            throw new QuotaExceededException(name, limit, used, requested, fileSize);
    }
}
