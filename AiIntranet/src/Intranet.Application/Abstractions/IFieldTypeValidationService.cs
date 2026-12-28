using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IFieldTypeValidationService
{
    Task<IReadOnlyDictionary<string, JsonElement>> ValidateAsync(IReadOnlyList<FieldDefinition> definitions,
        IReadOnlyDictionary<string, JsonElement> values, Guid siteId, Guid userId, CancellationToken ct);
}
