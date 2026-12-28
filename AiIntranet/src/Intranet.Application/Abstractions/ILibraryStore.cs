using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ILibraryStore
{
    Task<LibraryDefinition?> GetByIdAsync(Guid libraryId, CancellationToken ct);
    Task<LibraryDefinition?> GetBySlugAsync(Guid siteId, string slug, CancellationToken ct);
    Task<IReadOnlyList<LibraryDefinition>> GetBySiteAsync(Guid siteId, CancellationToken ct);
    Task<LibraryItem?> GetItemAsync(LibraryDefinition library, Guid itemId, CancellationToken ct);
    Task<LibraryFileVersion?> GetVersionAsync(LibraryDefinition library, Guid versionId, CancellationToken ct);
    Task<IReadOnlyList<LibraryItem>> GetItemsAsync(LibraryDefinition library, CancellationToken ct);
    Task<IReadOnlyList<LibraryFileEntry>> GetPublishedFilesAsync(LibraryDefinition library, CancellationToken ct);
    Task ArchiveAsync(LibraryDefinition library, LibraryItem item, CancellationToken ct);
    Task<long> GetUsageAsync(LibraryDefinition library, CancellationToken ct);
    Task<long> GetItemCountAsync(LibraryDefinition library, CancellationToken ct);
    Task<long> GetFileCountAsync(LibraryDefinition library, CancellationToken ct);
    Task CreateAsync(LibraryDefinition library, CancellationToken ct);
    Task UpdateAsync(LibraryDefinition library, CancellationToken ct);
    Task SaveUploadAsync(LibraryDefinition library, LibraryItem item, LibraryFileVersion version, CancellationToken ct);
    Task PublishAsync(LibraryDefinition library, LibraryItem item, LibraryFileVersion version, OutboxMessage message, CancellationToken ct);
}
