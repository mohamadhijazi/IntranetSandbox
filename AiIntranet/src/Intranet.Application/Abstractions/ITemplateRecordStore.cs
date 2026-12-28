using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ITemplateRecordStore
{
    Task SaveAsync(TemplateRecord template, CancellationToken ct);
    Task<TemplateRecord?> GetByIdAsync(Guid templateId, CancellationToken ct);
}
