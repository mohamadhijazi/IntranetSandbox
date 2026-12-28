using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ICustomAppStore
{
    Task<IReadOnlyList<CustomApp>> GetBySiteAsync(Guid siteId, CancellationToken cancellationToken);
    Task<CustomApp?> GetByIdAsync(Guid appId, CancellationToken cancellationToken);
    Task SaveAsync(CustomApp app, CancellationToken cancellationToken);
}
