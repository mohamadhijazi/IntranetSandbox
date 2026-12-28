using System.Data.Common;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public interface IDbConnectionFactory
{
    DatabaseProvider CoreProvider { get; }

    Task<DbConnection> CreateCoreConnectionAsync(CancellationToken ct);

    Task<DbConnection> CreateContentConnectionAsync(ContentDatabase contentDatabase, CancellationToken ct);

    Task RefreshCredentialCacheAsync(Guid contentDatabaseId, CancellationToken ct);
}
