namespace Intranet.Domain.Entities;

public sealed class ErrorRecord
{
    public required Guid Id { get; init; }
    public required string CorrelationId { get; init; }
    public required string Category { get; init; }
    public required string Severity { get; init; }
    public required string ExceptionType { get; init; }
    public required string RedactedMessage { get; init; }
    public required string StackFingerprint { get; init; }
    public required DateTimeOffset OccurredAt { get; init; }
}
