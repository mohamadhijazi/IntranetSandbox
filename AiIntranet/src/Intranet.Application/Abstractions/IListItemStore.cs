using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IListItemStore
{
    Task CreateAsync(ListDefinition list, ListItem item, ListItemVersion version, CancellationToken ct);
    Task<ListItem?> GetHeaderAsync(ListDefinition list, Guid itemId, CancellationToken ct);
    Task<ListItemVersion?> GetVersionAsync(ListDefinition list, Guid versionId, CancellationToken ct);
    Task<IReadOnlyList<ListItemVersion>> GetVersionsAsync(ListDefinition list, Guid itemId, CancellationToken ct);
    Task<IReadOnlyList<ListItem>> GetDueScheduledAsync(ListDefinition list, DateTimeOffset nowUtc, CancellationToken ct);
    Task<bool> AddVersionAsync(ListDefinition list, ListItem header, long expectedRowVersion, ListItemVersion version, CancellationToken ct);
    Task<bool> PublishAsync(ListDefinition list, ListItem header, long expectedRowVersion, ListItemVersion publishedVersion, OutboxMessage message, CancellationToken ct);
    Task<bool> ScheduleAsync(ListDefinition list, ListItem header, long expectedRowVersion, ListItemVersion scheduledVersion, DateTimeOffset publishAtUtc, CancellationToken ct);
    Task<bool> ArchiveAsync(ListDefinition list, Guid itemId, CancellationToken ct);
}
