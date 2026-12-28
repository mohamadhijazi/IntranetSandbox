using System.Text.Json;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public interface IFieldTypeHandler
{
    FieldType Handles { get; }
    Task<FieldValidationResult> ValidateAsync(FieldDefinition definition, JsonElement? value,
        IReadOnlyDictionary<string, JsonElement> row, Guid siteId, Guid userId, CancellationToken ct);
}

public sealed record FieldValidationResult(bool IsValid, JsonElement? Value, string? ErrorCode, string? Message);
