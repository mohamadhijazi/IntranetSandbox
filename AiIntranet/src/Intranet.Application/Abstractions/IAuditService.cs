using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IAuditService
{
    Task RecordAsync(AuditEntry entry, CancellationToken ct);
}
