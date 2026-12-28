using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ITemplateService
{
    Task<TemplateRecord> ExportAsync(Guid siteId, bool includeContent, CancellationToken ct);
    Task<Stream> ReadArchiveAsync(Guid templateId, CancellationToken ct);
    Task RestoreAsync(Guid templateId, string newSlug, string newTitle, Guid contentDatabaseId, Guid ownerUserId, CancellationToken ct);
}
