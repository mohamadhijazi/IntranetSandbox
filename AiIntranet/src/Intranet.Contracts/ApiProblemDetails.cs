namespace Intranet.Contracts;

public sealed class ApiProblemDetails
{
    public string Type { get; init; } = "about:blank";
    public required string Title { get; init; }
    public required int Status { get; init; }
    public required string Code { get; init; }
    public required string Detail { get; init; }
    public required string CorrelationId { get; init; }
    public IDictionary<string, string[]>? Errors { get; init; }
    public int? RetryAfterSeconds { get; init; }
    public IDictionary<string, object>? Extensions { get; init; }
}
