namespace Intranet.Application.Abstractions;

public interface IRequestAuditContext
{
    string CorrelationId { get; }
    string? ActorId { get; }
    string ActorType { get; }
    string? SourceIp { get; }
}
