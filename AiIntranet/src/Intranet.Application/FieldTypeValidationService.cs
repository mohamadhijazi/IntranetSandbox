using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Application;

public sealed class FieldTypeValidationService(IEnumerable<IFieldTypeHandler> handlers, IComputedFieldEvaluator? evaluator = null) : IFieldTypeValidationService
{
    private readonly IReadOnlyDictionary<Intranet.Domain.Enums.FieldType, IFieldTypeHandler> _handlers = handlers.ToDictionary(handler => handler.Handles);

    public async Task<IReadOnlyDictionary<string, JsonElement>> ValidateAsync(IReadOnlyList<FieldDefinition> definitions,
        IReadOnlyDictionary<string, JsonElement> values, Guid siteId, Guid userId, CancellationToken ct)
    {
        var normalized = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (values.Keys.Any(key => definitions.All(d => d.InternalName != key)))
            throw new System.ComponentModel.DataAnnotations.ValidationException("Unknown field name.");
        foreach (var definition in definitions.OrderBy(field => field.DisplayOrder))
        {
            if (!_handlers.TryGetValue(definition.Type, out var handler)) throw new InvalidOperationException("No validator is registered for this field type.");
            JsonElement? value = values.TryGetValue(definition.InternalName, out var provided) ? provided : null;
            var result = await handler.ValidateAsync(definition, value, values, siteId, userId, ct);
            if (!result.IsValid) throw new System.ComponentModel.DataAnnotations.ValidationException($"{definition.InternalName}: {result.Message} ({result.ErrorCode})");
            if (result.Value is { } normalizedValue) normalized[definition.InternalName] = normalizedValue;
        }
        foreach (var definition in definitions)
        {
            using var rules = JsonDocument.Parse(string.IsNullOrWhiteSpace(definition.ValidationRulesJson) ? "{}" : definition.ValidationRulesJson);
            var root = rules.RootElement;
            if (root.TryGetProperty("requiredIf", out var requiredIf) &&
                requiredIf.TryGetProperty("field", out var conditionField) && requiredIf.TryGetProperty("equals", out var conditionValue) &&
                values.TryGetValue(conditionField.GetString()!, out var source) && source.GetRawText() == conditionValue.GetRawText() &&
                (!normalized.TryGetValue(definition.InternalName, out var requiredValue) || requiredValue.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
                 requiredValue.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(requiredValue.GetString())))
                throw new System.ComponentModel.DataAnnotations.ValidationException($"{definition.InternalName} is required by a conditional rule.");

            if (root.TryGetProperty("compare", out var compare) && compare.TryGetProperty("field", out var leftName) &&
                compare.TryGetProperty("otherField", out var rightName) && compare.TryGetProperty("operator", out var operation) &&
                normalized.TryGetValue(leftName.GetString()!, out var left) && normalized.TryGetValue(rightName.GetString()!, out var right))
            {
                var comparison = string.Compare(left.ToString(), right.ToString(), StringComparison.Ordinal);
                var valid = operation.GetString() switch
                {
                    "eq" => left.GetRawText() == right.GetRawText(), "ne" => left.GetRawText() != right.GetRawText(),
                    "gt" => comparison > 0, "gte" => comparison >= 0, "lt" => comparison < 0, "lte" => comparison <= 0,
                    _ => false
                };
                if (!valid) throw new System.ComponentModel.DataAnnotations.ValidationException("A cross-field comparison rule failed.");
            }
        }
        foreach (var field in definitions.Where(f => f.Type == Domain.Enums.FieldType.Computed))
        {
            var row = definitions.ToDictionary(f => f.InternalName, f => normalized.GetValueOrDefault(f.InternalName, JsonSerializer.SerializeToElement<object?>(null)));
            var result = (evaluator ?? new ComputedFieldEvaluator()).Evaluate(field.ComputedExpression ?? "", row);
            if (result.ValueKind != JsonValueKind.Undefined) normalized[field.InternalName] = result;
        }
        return normalized;
    }
}
