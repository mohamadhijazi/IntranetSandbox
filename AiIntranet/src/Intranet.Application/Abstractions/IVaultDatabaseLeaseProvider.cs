using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IVaultDatabaseLeaseProvider
{
    Task<(string SecretRef, DateTimeOffset ExpiresUtc)> CreateLeaseAsync(DatabaseManagedAccount account, CancellationToken ct);

    Task RevokeLeaseAsync(string secretRef, CancellationToken ct);
}
