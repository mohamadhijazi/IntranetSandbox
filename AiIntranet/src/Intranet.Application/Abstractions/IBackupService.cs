namespace Intranet.Application.Abstractions;

public interface IBackupService
{
    Task<Stream> CreateSnapshotAsync(CancellationToken ct);
}
