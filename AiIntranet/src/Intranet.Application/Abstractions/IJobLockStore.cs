namespace Intranet.Application.Abstractions;

public interface IJobLockStore
{
    Task<bool> TryAcquireAsync(string jobId, string owner, DateTimeOffset nowUtc, DateTimeOffset leaseUntilUtc, CancellationToken cancellationToken);
    Task ReleaseAsync(string jobId, string owner, CancellationToken cancellationToken);
}
