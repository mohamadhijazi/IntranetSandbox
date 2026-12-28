using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IPersonalAccessTokenStore
{
    Task AddAsync(PersonalAccessToken token, CancellationToken ct);
    Task<PersonalAccessToken?> FindByPrefixAsync(string prefix, CancellationToken ct);
}
