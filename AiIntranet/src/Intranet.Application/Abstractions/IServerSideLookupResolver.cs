using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IServerSideLookupResolver
{
    Task<IReadOnlyList<IReadOnlyDictionary<string, JsonElement>>> ResolveAsync(ListDefinition sourceList,
        IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> rows, Guid userId, CancellationToken ct);
}
