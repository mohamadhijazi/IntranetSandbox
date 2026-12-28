namespace Intranet.Application.Abstractions;

public interface IStorageProvider
{
    Task WriteStreamAsync(Guid fileVersionId, Stream source, CancellationToken ct);

    Task ReadRangeAsync(Guid fileVersionId, long offset, long length, Stream destination, CancellationToken ct);
}
