using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IMediaStreamingService
{
    Task<(LibraryItem Item, LibraryFileVersion Version, bool CanStreamInline, string? FallbackReason)> GetDescriptorAsync(
        Guid siteId, Guid libraryId, Guid itemId, Guid userId, bool preview, CancellationToken ct);
    Task ReadRangeAsync(Guid fileVersionId, long offset, long length, Stream destination, CancellationToken ct);
    Task DownloadAsync(Guid fileVersionId, long length, Stream destination, CancellationToken ct);
}
