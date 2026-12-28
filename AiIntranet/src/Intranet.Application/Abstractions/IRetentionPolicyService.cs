namespace Intranet.Application.Abstractions;

public interface IRetentionPolicyService
{
    Task<bool> CanDeleteAsync(Guid resourceId, CancellationToken ct);
}
