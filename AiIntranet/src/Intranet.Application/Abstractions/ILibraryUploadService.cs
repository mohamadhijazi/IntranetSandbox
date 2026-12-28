using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ILibraryUploadService
{
    Task<(LibraryItem Item, LibraryFileVersion Version)> UploadAsync(Guid libraryId, Guid? itemId, Guid userId,
        string fileName, string claimedContentType, long? contentLength, Stream source, CancellationToken ct, string? folderPath = null, string? metadata = null);
}
