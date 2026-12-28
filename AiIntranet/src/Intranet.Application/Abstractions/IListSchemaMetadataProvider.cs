using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IListSchemaMetadataProvider
{
    Task<ListSchemaMetadata?> GetAsync(Guid listId, CancellationToken ct);
}
