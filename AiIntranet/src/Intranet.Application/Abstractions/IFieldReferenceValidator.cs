using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IFieldReferenceValidator
{
    Task<bool> IsValidReferenceAsync(FieldDefinition definition, JsonElement value, Guid siteId, Guid userId, CancellationToken ct);
}
