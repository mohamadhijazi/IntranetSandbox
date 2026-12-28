using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ICrossSiteGrantStore
{
    Task<IReadOnlyList<CrossSiteGrant>> GetAllAsync(CancellationToken ct);
    Task<CrossSiteGrant?> GetByIdAsync(Guid grantId, CancellationToken ct);
    Task SaveAsync(CrossSiteGrant grant, CancellationToken ct);
}
