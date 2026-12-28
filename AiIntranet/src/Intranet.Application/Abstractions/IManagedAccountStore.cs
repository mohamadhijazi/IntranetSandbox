using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IManagedAccountStore
{
    Task<DatabaseManagedAccount?> GetByIdAsync(Guid accountId, CancellationToken ct);

    Task<IReadOnlyList<DatabaseManagedAccount>> GetExpiredGraceAccountsAsync(DateTimeOffset nowUtc, CancellationToken ct);
    Task<IReadOnlyList<DatabaseManagedAccount>> GetDueAccountsAsync(DateTimeOffset nowUtc, CancellationToken ct);

    Task UpdateAsync(DatabaseManagedAccount account, CancellationToken ct);
}
