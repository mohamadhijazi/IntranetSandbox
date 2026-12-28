using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ITemplateRecordStore
{
    Task SaveAsync(TemplateRecord template, CancellationToken ct);
    Task<IReadOnlyList<TemplateRecord>> ListAsync(CancellationToken ct);
    Task ApproveAsync(TemplateRecord template, Guid adminId, CancellationToken ct);
    Task<TemplateRecord?> GetByIdAsync(Guid templateId, CancellationToken ct);
}
