using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ISkillGovernanceService
{
    Task<IReadOnlyList<SkillDocument>> GetPublishedSkillsAsync(Guid? siteId, CancellationToken ct);
    Task<SkillDocument> SaveDraftAsync(SkillDocument skill, CancellationToken ct);
    Task<SkillDocument> ApproveAsync(Guid skillId, string globalAdminId, bool isGlobalAdmin, CancellationToken ct);
}
