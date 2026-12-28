using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IContentDatabaseConnectionStringResolver
{
    Task<string> ResolveAsync(ContentDatabase contentDatabase, CancellationToken ct);

    Task<string> RefreshAsync(ContentDatabase contentDatabase, CancellationToken ct);
}
