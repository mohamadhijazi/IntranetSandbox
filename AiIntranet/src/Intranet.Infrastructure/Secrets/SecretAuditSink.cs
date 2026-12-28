using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Infrastructure.Secrets;

public sealed class SecretAuditSink(IAuditService auditService, IRequestAuditContext requestContext) : ISecretAuditSink
{
    public Task RecordSecretEventAsync(string action, string secretRef, CancellationToken ct) =>
        auditService.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(),
            ActorId = requestContext.ActorId,
            ActorType = requestContext.ActorType,
            Action = action,
            TargetType = "Secret",
            TargetId = secretRef,
            Scope = "SecretStore",
            CorrelationId = requestContext.CorrelationId,
            Outcome = "Succeeded",
            SourceIp = requestContext.SourceIp,
            SanitizedDetailsJson = JsonSerializer.Serialize(new { secretRef }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
}
