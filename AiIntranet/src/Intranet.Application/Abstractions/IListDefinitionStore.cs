using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IListDefinitionStore
{
    Task<ListDefinition?> GetByIdAsync(Guid listId, CancellationToken ct);
    Task<IReadOnlyList<ListDefinition>> GetBySiteAsync(Guid siteId, CancellationToken ct);
    Task<IReadOnlyList<ListDefinition>> GetAllAsync(CancellationToken ct);
    Task SaveAsync(ListDefinition list, CancellationToken ct);
    Task UpdateAsync(ListDefinition list, CancellationToken ct);
}
