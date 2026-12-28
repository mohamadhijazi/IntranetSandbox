namespace Intranet.Application.Abstractions;

public interface ISecretAuditSink
{
    Task RecordSecretEventAsync(string action, string secretRef, CancellationToken ct);
}
