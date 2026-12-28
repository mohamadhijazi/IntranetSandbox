namespace Intranet.Domain.Entities;

public sealed class AuditEntry
{
    public required Guid Id { get; init; }
    public string? ActorId { get; init; }
    public required string ActorType { get; init; }
    public required string Action { get; init; }
    public required string TargetType { get; init; }
    public string? TargetId { get; init; }
    public Guid? SiteId { get; init; }
    public required string Scope { get; init; }
    public string? SourceIp { get; init; }
    public required string CorrelationId { get; init; }
    public required string Outcome { get; init; }
    public required string SanitizedDetailsJson { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
}
