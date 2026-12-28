namespace Intranet.Application.Abstractions;

public interface IUploadQuarantineStore
{
    Task BeginAsync(Guid uploadId, CancellationToken ct);
    Task AppendAsync(Guid uploadId, int chunkIndex, ReadOnlyMemory<byte> bytes, CancellationToken ct);
    Task<Stream> OpenReadAsync(Guid uploadId, CancellationToken ct);
    Task DeleteAsync(Guid uploadId, CancellationToken ct);
}
