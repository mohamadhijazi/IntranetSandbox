using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IAiUsageService
{
    Task<AiUsageRecord> ReserveAsync(Guid userId, Guid siteId, string provider, string model, long promptTokens, string correlationId, CancellationToken cancellationToken);
    Task CompleteAsync(Guid usageId, long completionTokens, decimal estimatedCostUsd, string outcome, CancellationToken cancellationToken);
    Task<AiQuota> SetQuotaAsync(AiQuota quota, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiUsageRecord>> GetUserUsageAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiUsageRecord>> GetAllUsageAsync(CancellationToken cancellationToken);
}
