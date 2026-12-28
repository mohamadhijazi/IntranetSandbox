using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IDynamicListMigrationService
{
    Task CreateAsync(ListDefinition list, CancellationToken ct);
}
