using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IRetentionPolicyStore
{
    Task<IReadOnlyList<RetentionPolicy>> GetActiveAsync(Guid? resourceId, CancellationToken ct);
    Task SaveAsync(RetentionPolicy policy, CancellationToken ct);
}
