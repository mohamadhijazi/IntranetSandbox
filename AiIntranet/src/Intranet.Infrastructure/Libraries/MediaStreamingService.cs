using Intranet.Application.Abstractions;
using Intranet.Data.Configuration;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Microsoft.Extensions.Options;

namespace Intranet.Infrastructure.Libraries;

public sealed class MediaStreamingService(ILibraryStore libraries, IStorageProvider blobs,
    IPermissionEvaluator permissions, IOptions<MediaOptions> options) : IMediaStreamingService
{
    public async Task<(LibraryItem Item, LibraryFileVersion Version, bool CanStreamInline, string? FallbackReason)> GetDescriptorAsync(
        Guid siteId, Guid libraryId, Guid itemId, Guid userId, bool preview, CancellationToken ct)
    {
        var library = await libraries.GetByIdAsync(libraryId, ct) ?? throw new KeyNotFoundException("Library not found.");
        if (library.SiteId != siteId) throw new KeyNotFoundException("Library not found.");
        var required = preview ? PermissionMask.ViewDraftPreview : PermissionMask.ViewPublished;
        if (!await permissions.AuthorizeAsync(userId, itemId, required, ct)) throw new UnauthorizedAccessException("The user cannot stream this item.");
        var item = await libraries.GetItemAsync(library, itemId, ct) ?? throw new KeyNotFoundException("Library item not found.");
        if (item.PublishStatus == ListPublishStatus.Archived) throw new KeyNotFoundException("The file was removed.");
        var versionId = preview ? item.LatestVersionId : item.CurrentPublishedVersionId
            ?? throw new KeyNotFoundException("No published file version exists.");
        var version = await libraries.GetVersionAsync(library, versionId, ct) ?? throw new KeyNotFoundException("Library file version not found.");
        var extensionSupported = version.Extension is ".mp4" or ".webm";
        var maxInline = Math.Max(1, options.Value.MaxInlineStreamFileSizeBytes);
        var reason = version.SizeBytes > maxInline ? "file-too-large" : !extensionSupported ? "unsupported-format" : null;
        return (item, version, reason is null, reason);
    }

    public Task ReadRangeAsync(Guid fileVersionId, long offset, long length, Stream destination, CancellationToken ct) =>
        blobs.ReadRangeAsync(fileVersionId, offset, length, destination, ct);

    public Task DownloadAsync(Guid fileVersionId, long length, Stream destination, CancellationToken ct) =>
        blobs.ReadRangeAsync(fileVersionId, 0, length, destination, ct);
}
