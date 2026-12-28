using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IContentDatabaseRegistry
{
    Task<ContentDatabase?> GetByIdAsync(Guid contentDatabaseId, CancellationToken ct);
    Task<IReadOnlyList<ContentDatabase>> GetAllAsync(CancellationToken ct);
}
