using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IFieldUniquenessValidator
{
    Task<bool> IsUniqueAsync(ListDefinition list, FieldDefinition field, JsonElement value, Guid? excludeItemId, CancellationToken ct);
}
