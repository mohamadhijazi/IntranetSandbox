using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Security;

public sealed class RetentionPolicyService(IRetentionPolicyStore policies, IAuditService audit) : IRetentionPolicyService
{
    public async Task<bool> CanDeleteAsync(Guid resourceId, CancellationToken ct)
    {
        var holds = (await policies.GetActiveAsync(resourceId, ct)).Where(policy => policy.LegalHold).ToArray();
        if (holds.Length == 0) return true;
        await audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorType = "Service", Action = "LegalHoldDeletionBlocked",
            TargetType = "RetentionResource", TargetId = resourceId.ToString("D"), Scope = "Retention",
            CorrelationId = "system", Outcome = "Blocked",
            SanitizedDetailsJson = JsonSerializer.Serialize(new { policyIds = holds.Select(policy => policy.Id) }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
        return false;
    }
}
