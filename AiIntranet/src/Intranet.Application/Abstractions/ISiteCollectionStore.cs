using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ISiteCollectionStore
{
    Task<SiteCollection?> GetBySlugAsync(string slug, CancellationToken ct);
    Task<SiteCollection?> GetByIdAsync(Guid siteId, CancellationToken ct);
    Task<IReadOnlyList<SiteCollection>> GetAllAsync(CancellationToken ct);
    Task CreateAsync(SiteCollection site, Guid ownerUserId, CancellationToken ct);
    Task UpdateAsync(SiteCollection site, CancellationToken ct);
}
