using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ISearchIndexAdapter
{
    Task IndexDocumentAsync(SearchDocument document, CancellationToken cancellationToken);
    Task DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SearchDocument>> SearchAsync(string query, IReadOnlySet<string> principalIds, bool includeDrafts, CancellationToken cancellationToken);
    Task<bool> GetHealthAsync(CancellationToken cancellationToken);
}
