using System.Text.Json;

namespace Intranet.Domain.Entities;

public sealed record ListQueryFilter(string Field, string Operator, JsonElement Value);
