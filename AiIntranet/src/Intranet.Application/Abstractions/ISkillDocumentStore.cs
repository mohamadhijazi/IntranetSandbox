using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ISkillDocumentStore
{
    Task<IReadOnlyList<SkillDocument>> GetAllAsync(CancellationToken ct);
    Task<SkillDocument?> GetByIdAsync(Guid id, CancellationToken ct);
    Task SaveAsync(SkillDocument skill, CancellationToken ct);
}
