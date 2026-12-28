using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Web.Cms;

public sealed class FilePublisher(ILibraryStore libraries, ISearchIndexAdapter searchIndex,
    IBlobChunkStore blobs, ITextExtractor textExtractor)
{
    public async Task PublishAsync(LibraryDefinition library, LibraryItem item, LibraryFileVersion version,
        string correlationId, CancellationToken ct)
    {
        var libraryId = library.Id;
        var itemId = item.Id;
        var priorMajor = item.CurrentPublishedVersionId is { } currentPublishedId
            ? (await libraries.GetVersionAsync(library, currentPublishedId, ct))?.MajorVersion ?? 0
            : 0;
        version.MajorVersion = priorMajor + 1;
        version.MinorVersion = 0;
        var message = new Intranet.Domain.Entities.OutboxMessage
        {
            Id = Guid.NewGuid(), EventType = "content.published", AggregateId = itemId.ToString("D"), SiteId = library.SiteId,
            PayloadJson = JsonSerializer.Serialize(new { libraryId, itemId, versionId = version.Id }),
            CorrelationId = correlationId, Status = "Pending", CreatedUtc = DateTimeOffset.UtcNow
        };
        await libraries.PublishAsync(library, item, version, message, ct);
        var extractedText = version.FileName;
        if (version.SizeBytes is > 0 and <= 32 * 1024 * 1024)
        {
            try
            {
                await using var content = new MemoryStream();
                await blobs.ReadRangeAsync(version.Id, 0, version.SizeBytes, content, ct);
                content.Position = 0;
                extractedText = await textExtractor.ExtractTextAsync(version.FileName, content, ct);
            }
            catch (NotSupportedException) { }
            catch (InvalidDataException) { }
            catch (System.Xml.XmlException) { }
        }
        await searchIndex.IndexDocumentAsync(new Intranet.Domain.Entities.SearchDocument
        {
            Id = item.Id, ResourceId = item.Id, ParentResourceId = library.Id, SiteId = library.SiteId, ResourceType = "LibraryItem",
            Title = version.FileName, Text = extractedText, PublishStatus = "Published", UpdatedUtc = DateTimeOffset.UtcNow
        }, ct);
    }
}
