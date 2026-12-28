using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IAuthProviderStore
{
    Task<IReadOnlyList<AuthProviderConfig>> GetProvidersAsync(CancellationToken ct);
    Task<AuthProviderConfig?> GetProviderByIdAsync(Guid id, CancellationToken ct);
    Task<AuthProviderConfig?> GetProviderByNameAsync(string name, CancellationToken ct);
    Task<Guid> CreateProviderAsync(AuthProviderConfig provider, CancellationToken ct);
    Task<bool> UpdateProviderAsync(AuthProviderConfig provider, CancellationToken ct);
    Task<bool> DeleteProviderAsync(Guid id, CancellationToken ct);
}
