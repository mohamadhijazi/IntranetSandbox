using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IQuotaPolicyStore
{
    Task<QuotaPolicy?> GetForResourceAsync(Guid resourceId, CancellationToken ct);
    Task SaveAsync(Intranet.Domain.Entities.QuotaPolicy policy, CancellationToken ct);
}
