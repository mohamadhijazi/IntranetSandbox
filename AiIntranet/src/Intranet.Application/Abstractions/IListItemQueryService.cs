using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IListItemQueryService
{
    Task<IReadOnlyList<IReadOnlyDictionary<string, JsonElement>>> QueryPublishedAsync(Guid listId, Guid userId,
        IReadOnlyList<ListQueryFilter> filters, IReadOnlyList<ListQuerySort> sorts, int take, int skip, CancellationToken ct);
}
