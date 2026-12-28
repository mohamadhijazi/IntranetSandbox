using System.Text.Json;

namespace Intranet.Application.Abstractions;

public interface IComputedFieldEvaluator
{
    JsonElement Evaluate(string expression, IReadOnlyDictionary<string, JsonElement> row);
}
