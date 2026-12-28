using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IListViewStore
{
    Task SaveAsync(ListView view, CancellationToken ct);
    Task<IReadOnlyList<ListView>> GetByListAsync(Guid listId, CancellationToken ct);
}
