using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Security;

public sealed class CrossSiteGovernanceService(ICrossSiteGrantStore grants, IAuditService audit) : ICrossSiteGovernanceService
{
    public async Task<bool> AuthorizeAsync(Guid sourceSiteId, Guid targetSiteId, Guid? resourceId,
        CrossSiteAction action, string principalId, CancellationToken ct)
    {
        if (sourceSiteId == targetSiteId) return true;
        var now = DateTimeOffset.UtcNow;
        return (await grants.GetAllAsync(ct)).Any(grant =>
            grant.SourceSiteId == sourceSiteId && grant.TargetSiteId == targetSiteId &&
            (grant.TargetResourceId is null || grant.TargetResourceId == resourceId) &&
            grant.AllowedActions.HasFlag(action) && string.Equals(grant.PrincipalId, principalId, StringComparison.Ordinal) &&
            grant.ApprovedByAdminId is not null && grant.IsActive && grant.RevokedUtc is null &&
            grant.StartsUtc <= now && grant.ExpiresUtc > now);
    }

    public async Task RevokeAsync(Guid grantId, string administratorId, CancellationToken ct)
    {
        var grant = await grants.GetByIdAsync(grantId, ct) ?? throw new KeyNotFoundException("Cross-site grant not found.");
        grant.RevokedUtc = DateTimeOffset.UtcNow;
        grant.IsActive = false;
        await grants.SaveAsync(grant, ct);
        await audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = administratorId, ActorType = "User", Action = "CrossSiteGrantRevoked",
            TargetType = "CrossSiteGrant", TargetId = grantId.ToString("D"), SiteId = grant.SourceSiteId,
            Scope = "CrossSiteGovernance", CorrelationId = "system", Outcome = "Succeeded",
            SanitizedDetailsJson = JsonSerializer.Serialize(new { grant.SourceSiteId, grant.TargetSiteId }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
    }
}
