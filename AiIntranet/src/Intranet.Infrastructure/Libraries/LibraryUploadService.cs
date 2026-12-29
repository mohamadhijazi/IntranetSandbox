using Intranet.Data;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Intranet.Application.Abstractions;
using Intranet.Application.Exceptions;
using Intranet.Data.Configuration;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Infrastructure.Malware;
using Microsoft.Extensions.Options;

namespace Intranet.Infrastructure.Libraries;

public sealed class LibraryUploadService(ILibraryStore libraries, IStorageProvider blobs, IMalwareScanner scanner,
    IQuotaEnforcementService quotas, IPermissionEvaluator permissions, IAuditService audit,
    IUploadQuarantineStore quarantine, IRequestAuditContext requestContext,
    PortalStore store, IFieldTypeValidationService validation, IOptions<LibraryUploadOptions> options) : ILibraryUploadService
{
    public async Task<(LibraryItem Item, LibraryFileVersion Version)> UploadAsync(Guid libraryId, Guid? itemId,
        Guid userId, string fileName, string claimedContentType, long? contentLength, Stream source, CancellationToken ct, string? folderPath = null, string? metadata = null)
    {
        var library = await libraries.GetByIdAsync(libraryId, ct) ?? throw new KeyNotFoundException("Library not found.");
        var permission = itemId is null ? PermissionMask.Create : PermissionMask.Edit;
        if (!await permissions.AuthorizeAsync(userId, library.Id, permission, ct))
            throw new UnauthorizedAccessException("The user cannot upload to this library.");
        var currentItem = itemId is { } existingId ? await libraries.GetItemAsync(library, existingId, ct) : null;
        if (itemId is not null && currentItem is null) throw new KeyNotFoundException("Library item not found.");
        var latest = currentItem is null ? null : await libraries.GetVersionAsync(library, currentItem.LatestVersionId, ct);
        if (currentItem is not null && (currentItem.PublishStatus == ListPublishStatus.Archived ||
            !await permissions.AuthorizeAsync(userId, currentItem.Id, PermissionMask.Edit, ct)))
            throw new UnauthorizedAccessException("The file cannot be edited.");
        folderPath ??= latest?.FolderPath ?? "/";
        var fields = JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(metadata ?? latest?.CustomMetadataJson ?? "{}")
            ?? throw new ValidationException("Invalid file metadata.");
        foreach (var computed in library.Fields.Where(f => f.Type == FieldType.Computed)) fields.Remove(computed.InternalName);
        var values = await validation.ValidateAsync(library.Fields, fields, library.SiteId, userId, ct);
        var normalizedName = Path.GetFileName(fileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(normalizedName) || normalizedName.Length > 255 || normalizedName != fileName || fileName.Any(char.IsControl))
            throw new FileUploadRejectedException("INVALID_FILE_NAME", "The file name is invalid.");
        foreach (var other in await store.FilesAsync(library, true, ct))
        {
            if (other.LibraryItemId == itemId) continue;
            if (other.FileName.Equals(normalizedName, StringComparison.OrdinalIgnoreCase) &&
                other.FolderPath.Equals(folderPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A file with that name already exists in this folder.");
            foreach (var field in library.Fields.Where(f => f.IsUnique))
            {
                var metadataFields = JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(other.CustomMetadataJson)!;
                if (values.TryGetValue(field.InternalName, out var value) && value.ValueKind != JsonValueKind.Null &&
                    metadataFields.TryGetValue(field.InternalName, out var old) && JsonElement.DeepEquals(value, old))
                    throw new ValidationException(field.InternalName + " must be unique.");
            }
        }
        var policy = await store.SettingAsync<LibraryUploadOptions>("library-upload", ct) ?? options.Value;
        var extension = Path.GetExtension(normalizedName).ToLowerInvariant();
        if ((policy.BlockedExtensions ?? []).Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new FileUploadRejectedException("BLOCKED_FILE_EXTENSION", "This file extension is blocked.");
        if (policy.AllowedExtensions is { Length: > 0 } allowed &&
            !allowed.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new FileUploadRejectedException("EXTENSION_NOT_ALLOWED", "This file extension is not in the administrator-approved whitelist.");
        if (contentLength > policy.MaxUploadBytes)
            throw new FileUploadRejectedException("FILE_SIZE_INVALID", "The file exceeds the configured upload limit.");
        var (mime, scanSource) = await DetermineMimeAsync(source, extension, claimedContentType, ct);
        source = scanSource;
        var declaredSize = source.CanSeek ? source.Length - source.Position : contentLength is > 0 ? contentLength : null;
        var uploadId = Guid.NewGuid();
        await quarantine.BeginAsync(uploadId, ct);
        var tee = new QuarantineTeeStream(source, quarantine, uploadId);
        long size;
        try
        {
            try
            {
                await scanner.ScanAsync(tee, ct);
            }
            catch (MalwareScannerUnavailableException)
            {
                var MALpolicy = await store.SettingAsync<MalwareScanOptions>("malware-scan", ct);
                if (MALpolicy?.AllowUploadWhenUnavailable != true)
                {
                    throw new FileUploadRejectedException("MALWARE_SCAN_UNAVAILABLE",
                        "The malware scanner is unavailable and uploads are configured to reject while it is offline.");
                }
                await tee.CopyToAsync(Stream.Null, 64 * 1024, ct);
                await RecordAsync(userId, library, extension, "MalwareScanUnavailable", "AllowedByPolicy", ct);
            }
            if (declaredSize.HasValue && declaredSize.Value > 0 && tee.BytesRead < declaredSize.Value)
                await tee.CopyToAsync(Stream.Null, 64 * 1024, ct);
            size = tee.BytesRead;
            if (size < 0 || size > policy.MaxUploadBytes)
                throw new FileUploadRejectedException("FILE_SIZE_INVALID",
                    $"The uploaded size ({size} bytes) is outside the configured limit ({policy.MaxUploadBytes} bytes).");
            if (declaredSize.HasValue && declaredSize.Value >= 0 && tee.BytesRead != declaredSize.Value)
                throw new FileUploadRejectedException("FILE_SIZE_MISMATCH",
                    $"The received file length ({tee.BytesRead} bytes) did not match the declared size ({declaredSize.Value} bytes).");

            var currentStorage = await libraries.GetUsageAsync(library, ct);
            var itemCount = await libraries.GetItemCountAsync(library, ct);
            var fileCount = await libraries.GetFileCountAsync(library, ct);
            await quotas.EnsureWithinQuotaAsync(library.Id, currentStorage, itemCount, fileCount, 0,
                size, addingItem: itemId is null, addingFile: true, addingVersion: itemId is not null, ct);
        }
        catch (Exception exception)
        {
            await quarantine.DeleteAsync(uploadId, CancellationToken.None);
            if (exception is FileUploadRejectedException rejected)
                await RecordAsync(userId, library, extension, "FileUploadRejected", "Rejected", ct,
                    new { rejected.Code, rejected.Message });
            else
                await RecordAsync(userId, library, extension, "FileUploadRejected", "Rejected", ct,
                    new { Error = exception.GetType().Name, exception.Message });
            throw;
        }

        var major = currentItem?.CurrentPublishedVersionId is { } publishedId
            ? (await libraries.GetVersionAsync(library, publishedId, ct))?.MajorVersion ?? 0
            : latest?.MajorVersion ?? 0;
        var minor = currentItem is null ? 1 : latest is not null && latest.MajorVersion == major ? latest.MinorVersion + 1 : 1;
        var now = DateTimeOffset.UtcNow;
        var versionId = Guid.NewGuid();
        var item = currentItem ?? new LibraryItem
        {
            Id = Guid.NewGuid(), LibraryId = library.Id, LatestVersionId = versionId,
            PublishStatus = ListPublishStatus.Draft, RowVersion = 1, CreatedBy = userId, CreatedUtc = now, UpdatedUtc = now
        };
        var version = new LibraryFileVersion
        {
            Id = versionId, LibraryItemId = item.Id, MajorVersion = major, MinorVersion = minor,
            Status = ListPublishStatus.Draft, FileName = normalizedName, Extension = extension, NormalizedMimeType = mime,
            FolderPath = folderPath, CustomMetadataJson = JsonSerializer.Serialize(values),
            SizeBytes = size, Sha256 = string.Empty, AuthorId = userId, CreatedUtc = now
        };
        try
        {
            await using var cleanUpload = await quarantine.OpenReadAsync(uploadId, ct);
            using var hashing = new HashingReadStream(cleanUpload);
            await blobs.WriteStreamAsync(version.Id, hashing, ct);
            version.Sha256 = hashing.GetSha256();
        }
        finally
        {
            await quarantine.DeleteAsync(uploadId, CancellationToken.None);
        }
        item.LatestVersionId = version.Id;
        item.PublishStatus = ListPublishStatus.Draft;
        item.UpdatedUtc = now;
        await libraries.SaveUploadAsync(library, item, version, ct);
        await RecordAsync(userId, library, extension, "FileUploaded", "Succeeded", ct);
        return (item, version);
    }

    private static async Task<(string Mime, Stream Rewound)> DetermineMimeAsync(Stream source, string extension, string claimed, CancellationToken ct)
    {
        var original = source.CanSeek ? source.Position : 0;
        var prefix = new byte[1024];
        var total = 0;
        while (total < prefix.Length)
        {
            var read = await source.ReadAsync(prefix.AsMemory(total), ct);
            if (read == 0) break;
            total += read;
        }
        var rewindable = source.CanSeek;
        if (rewindable) source.Position = original;
        else source = new PrefixReadStream(prefix.AsMemory(0, total).ToArray(), source);
        prefix = prefix[..total];
        string? detected = extension switch
        {
            ".pdf" => "application/pdf",
            ".png" => prefix.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png" : null,
            ".jpg" or ".jpeg" => prefix.AsSpan().StartsWith(new byte[] { 255, 216, 255 }) ? "image/jpeg" : null,
            ".gif" => Starts(prefix, "GIF8"u8) ? "image/gif" : null,
            ".webp" => prefix.Length >= 12 && Starts(prefix, "RIFF"u8) && Encoding.ASCII.GetString(prefix, 8, 4) == "WEBP" ? "image/webp" : null,
            ".docx" => prefix.AsSpan().StartsWith(new byte[] { 80, 75, 3, 4 }) ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document" : null,
            ".xlsx" => prefix.AsSpan().StartsWith(new byte[] { 80, 75, 3, 4 }) ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : null,
            ".pptx" => prefix.AsSpan().StartsWith(new byte[] { 80, 75, 3, 4 }) ? "application/vnd.openxmlformats-officedocument.presentationml.presentation" : null,
            ".zip" => prefix.AsSpan().StartsWith(new byte[] { 80, 75, 3, 4 }) ? "application/zip" : null,
            ".mp4" => prefix.Length >= 8 && Encoding.ASCII.GetString(prefix, 4, 4) == "ftyp" ? "video/mp4" : null,
            ".webm" => prefix.AsSpan().StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 }) ? "video/webm" : null,
            ".html" or ".htm" => !prefix.Contains((byte)0) ? "text/html" : null,
            ".txt" or ".csv" or ".md" or ".vtt" or ".srt" or ".json" or ".xml" => !prefix.Contains((byte)0) ? "text/plain" : null,
            // Other admin-whitelisted extensions without a built-in magic-byte rule are allowed safely as octet-stream.
            _ => "application/octet-stream"
        };
        if (detected is null) throw new FileUploadRejectedException("FILE_SIGNATURE_MISMATCH", "The file signature does not match an allowed file format.");
        var claimedMediaType = claimed?.Split(';', 2)[0].Trim();
        if (detected != "application/octet-stream" && !string.IsNullOrWhiteSpace(claimedMediaType) &&
            !claimedMediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(claimedMediaType, detected, StringComparison.OrdinalIgnoreCase))
            throw new FileUploadRejectedException("MIME_TYPE_MISMATCH", "The declared MIME type does not match the file signature.");
        return (detected, source);
    }

    private async Task RecordAsync(Guid userId, LibraryDefinition library, string extension, string action, string outcome, CancellationToken ct,
        object? extra = null)
    {
        var details = new Dictionary<string, object> { ["extension"] = extension };
        if (extra is not null)
            details["extra"] = extra;
        await audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = userId.ToString("D"), ActorType = "User", Action = action,
            TargetType = "Library", TargetId = library.Id.ToString("D"), SiteId = library.SiteId,
            Scope = "LibraryUpload", CorrelationId = requestContext.CorrelationId, SourceIp = requestContext.SourceIp, Outcome = outcome,
            SanitizedDetailsJson = System.Text.Json.JsonSerializer.Serialize(details), TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
    }

    private static bool Starts(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> prefix) => bytes.StartsWith(prefix);

    private sealed class PrefixReadStream(byte[] prefix, Stream tail) : Stream
    {
        private int _offset;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset < prefix.Length)
            {
                var count = Math.Min(buffer.Length, prefix.Length - _offset);
                prefix.AsMemory(_offset, count).CopyTo(buffer); _offset += count; return count;
            }
            return await tail.ReadAsync(buffer, cancellationToken);
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class HashingReadStream(Stream inner) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private string? _digest;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) { var read = inner.Read(buffer, offset, count); if (read > 0) _hash.AppendData(buffer, offset, read); return read; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { var read = await inner.ReadAsync(buffer, cancellationToken); if (read > 0) _hash.AppendData(buffer.Span[..read]); return read; }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadArrayAsync(buffer, offset, count, cancellationToken);
        private async Task<int> ReadArrayAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        { var read = await inner.ReadAsync(buffer.AsMemory(offset, count), ct); if (read > 0) _hash.AppendData(buffer, offset, read); return read; }
        public string GetSha256() => _digest ??= Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();
        protected override void Dispose(bool disposing) { if (disposing) _hash.Dispose(); base.Dispose(disposing); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
