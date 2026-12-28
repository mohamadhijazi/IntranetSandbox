using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ISubsiteStore
{
    Task<IReadOnlyList<Subsite>> GetBySiteAsync(Guid siteId, CancellationToken ct);
    Task<Subsite> CreateAsync(Subsite subsite, CancellationToken ct);
}
