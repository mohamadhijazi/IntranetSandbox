namespace Intranet.Application.Abstractions;

public interface IQuotaEnforcementService
{
    Task EnsureWithinQuotaAsync(Guid resourceId, long currentStorageBytes, long currentItemCount,
        long currentFileCount, long currentVersionCount, long requestedBytes, bool addingItem,
        bool addingFile, bool addingVersion, CancellationToken ct);
}
