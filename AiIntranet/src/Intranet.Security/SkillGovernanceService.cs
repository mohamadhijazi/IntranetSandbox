using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Security;

public sealed class SkillGovernanceService(ISkillDocumentStore store, IAuditService audit) : ISkillGovernanceService
{
    public async Task<IReadOnlyList<SkillDocument>> GetPublishedSkillsAsync(Guid? siteId, CancellationToken ct) =>
        (await store.GetAllAsync(ct)).Where(skill => !string.IsNullOrWhiteSpace(skill.PublishedMarkdown) &&
            (skill.Status == SkillStatus.Published || skill.Status == SkillStatus.PendingApproval) &&
            (skill.Scope == SkillScope.Global || skill.SiteId == siteId)).ToArray();

    public async Task<SkillDocument> SaveDraftAsync(SkillDocument skill, CancellationToken ct)
    {
        skill.DraftMarkdown = StripSecretLikeValues(skill.DraftMarkdown);
        skill.Status = SkillStatus.PendingApproval;
        skill.ApprovedByAdminId = null;
        skill.UpdatedUtc = DateTimeOffset.UtcNow;
        skill.Version++;
        await store.SaveAsync(skill, ct);
        return skill;
    }

    public async Task<SkillDocument> ApproveAsync(Guid skillId, string globalAdminId, bool isGlobalAdmin, CancellationToken ct, int? version = null)
    {
        if (!isGlobalAdmin) throw new UnauthorizedAccessException("Only a Global Organization Administrator may approve governed skills.");
        var skill = await store.GetByIdAsync(skillId, ct) ?? throw new KeyNotFoundException("Skill document not found.");
        if (version.HasValue && version != skill.Version) throw new InvalidOperationException("The skill changed. Review the latest draft.");
        skill.PublishedMarkdown = StripSecretLikeValues(skill.DraftMarkdown);
        skill.Status = SkillStatus.Published;
        skill.ApprovedByAdminId = globalAdminId;
        skill.UpdatedUtc = DateTimeOffset.UtcNow;
        await store.SaveAsync(skill, ct);
        await audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = globalAdminId, ActorType = "User", Action = "SkillApproved",
            TargetType = "SkillDocument", TargetId = skillId.ToString("D"), SiteId = skill.SiteId,
            Scope = skill.Scope.ToString(), CorrelationId = "system", Outcome = "Succeeded",
            SanitizedDetailsJson = System.Text.Json.JsonSerializer.Serialize(new { skill.Kind, skill.FileName, skill.Version }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
        return skill;
    }

    private static string StripSecretLikeValues(string markdown) => System.Text.RegularExpressions.Regex.Replace(
        markdown,
        "(?im)(api[_-]?key|password|secret|token|connection[_-]?string)\\s*[:=]\\s*[^\\s`]+",
        "$1=[REDACTED]",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
