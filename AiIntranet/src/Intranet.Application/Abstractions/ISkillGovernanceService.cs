using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public interface ISkillGovernanceService
{
    Task<IReadOnlyList<SkillDocument>> GetPublishedSkillsAsync(Guid? siteId, CancellationToken ct);
    Task<SkillDocument> SaveDraftAsync(SkillDocument skill, CancellationToken ct);
    Task<SkillDocument> ApproveAsync(Guid skillId, string globalAdminId, bool isGlobalAdmin, CancellationToken ct, int? version = null);
}

public static class SkillSelection
{
    public static async Task<SkillDocument[]> EffectiveAsync(this ISkillGovernanceService skills, Guid siteId,
        IEnumerable<Guid> ancestors, Guid? appId, CancellationToken ct)
    {
        var path = ancestors.ToList();
        int Level(SkillDocument skill) => skill.Scope switch
        {
            SkillScope.Global when skill.SiteId is null && skill.SubsiteId is null && skill.AppId is null => 0,
            SkillScope.SiteCollection when skill.SiteId == siteId && skill.SubsiteId is null && skill.AppId is null => 1,
            SkillScope.Subsite when skill.SiteId == siteId && skill.SubsiteId is Guid id && path.Contains(id) && skill.AppId is null => 2 + path.IndexOf(id),
            SkillScope.App when appId.HasValue && skill.AppId == appId && skill.SiteId == siteId &&
                skill.SubsiteId == (path.Count == 0 ? (Guid?)null : path[^1]) => 2 + path.Count,
            _ => -1
        };
        return (await skills.GetPublishedSkillsAsync(siteId, ct)).Where(s => Level(s) >= 0)
            .OrderBy(Level).ThenByDescending(s => s.Kind == SkillKind.Security)
            .ThenBy(s => s.FileName, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
