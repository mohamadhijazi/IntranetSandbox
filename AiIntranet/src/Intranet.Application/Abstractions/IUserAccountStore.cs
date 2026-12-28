using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IUserAccountStore
{
    Task<UserEntity?> FindByNameAsync(string normalizedUserName, CancellationToken ct);
    Task<UserEntity?> FindByIdAsync(Guid userId, CancellationToken ct);
    Task<UserEntity?> FindByExternalLoginAsync(string provider, string subject, CancellationToken ct);
    Task UpsertAsync(UserEntity user, CancellationToken ct);
}
