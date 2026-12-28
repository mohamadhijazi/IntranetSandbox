using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;

namespace Intranet.Application;

/// <summary>Deterministic, allow-listed field expression evaluator. It never compiles or executes code.</summary>
public sealed class ComputedFieldEvaluator : IComputedFieldEvaluator
{
    private static readonly Regex Call = new("^(?<name>[a-z]+)\\((?<args>.*)\\)$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public JsonElement Evaluate(string expression, IReadOnlyDictionary<string, JsonElement> row)
    {
        var match = Call.Match(expression.Trim());
        if (!match.Success) throw new ArgumentException("Computed expression syntax is invalid.", nameof(expression));
        var name = match.Groups["name"].Value;
        var values = match.Groups["args"].Value.Split(',', StringSplitOptions.TrimEntries).Select(argument => Resolve(argument, row)).ToArray();
        return name switch
        {
            "concat" => JsonSerializer.SerializeToElement(string.Concat(values.Select(ToStringValue))),
            "lower" when values.Length == 1 => JsonSerializer.SerializeToElement(ToStringValue(values[0]).ToLowerInvariant()),
            "upper" when values.Length == 1 => JsonSerializer.SerializeToElement(ToStringValue(values[0]).ToUpperInvariant()),
            "coalesce" => values.FirstOrDefault(value => value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)),
            "sum" => JsonSerializer.SerializeToElement(values.Where(v => v.ValueKind != JsonValueKind.Null).Sum(value =>
                decimal.TryParse(value.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                    ? number : throw new ArgumentException("Sum requires numeric fields."))),
            _ => throw new ArgumentException("Computed expression function is unsupported.", nameof(expression))
        };
    }

    private static JsonElement Resolve(string argument, IReadOnlyDictionary<string, JsonElement> row)
    {
        if (argument.Length >= 2 && argument[0] == '\'' && argument[^1] == '\'')
            return JsonSerializer.SerializeToElement(argument[1..^1].Replace("''", "'", StringComparison.Ordinal));
        if (decimal.TryParse(argument, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)) return JsonSerializer.SerializeToElement(number);
        if (row.TryGetValue(argument, out var value)) return value;
        throw new ArgumentException("Computed expression references an unknown field.", nameof(argument));
    }

    private static string ToStringValue(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.ToString();
}
