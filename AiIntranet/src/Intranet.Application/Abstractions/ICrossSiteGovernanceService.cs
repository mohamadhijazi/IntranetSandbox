using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public interface ICrossSiteGovernanceService
{
    Task<bool> AuthorizeAsync(Guid sourceSiteId, Guid targetSiteId, Guid? resourceId,
        CrossSiteAction action, string principalId, CancellationToken ct);
    Task RevokeAsync(Guid grantId, string administratorId, CancellationToken ct);
}
