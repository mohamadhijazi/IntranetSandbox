using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IAlternateAccessMappingStore
{
    Task<IReadOnlyList<AlternateAccessMapping>> GetActiveAsync(CancellationToken ct);
    Task<AlternateAccessMapping?> GetByIdAsync(Guid id, CancellationToken ct);
    Task SaveAsync(AlternateAccessMapping mapping, CancellationToken ct);
}
