using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public sealed record ListVersionSnapshot(ListItem Header, ListItemVersion Version);

public interface IListItemVersioningService
{
    Task<ListVersionSnapshot> CreateDraftAsync(Guid listId, Guid authorId, string fieldValuesJson, string localeValuesJson, string? changeNote, CancellationToken ct);
    Task<ListVersionSnapshot> EditDraftAsync(Guid listId, Guid itemId, Guid authorId, string fieldValuesJson, string localeValuesJson, string? changeNote, CancellationToken ct, Guid? expectedVersionId = null);
    Task<ListVersionSnapshot> SubmitForReviewAsync(Guid listId, Guid itemId, Guid reviewerId, CancellationToken ct);
    Task<ListVersionSnapshot> PublishAsync(Guid listId, Guid itemId, Guid actorId, string correlationId, CancellationToken ct);
    Task<ListVersionSnapshot> ScheduleAsync(Guid listId, Guid itemId, Guid actorId, DateTimeOffset publishAtUtc, CancellationToken ct);
    Task<ListVersionSnapshot> GetVisibleAsync(Guid listId, Guid itemId, Guid userId, bool preview, CancellationToken ct);
    Task<JsonElement> CompareAsync(Guid listId, Guid itemId, Guid firstVersionId, Guid secondVersionId, Guid userId, CancellationToken ct);
    Task<ListVersionSnapshot> RestoreAsync(Guid listId, Guid itemId, Guid versionId, Guid actorId, CancellationToken ct);
    Task<int> PublishDueScheduledAsync(DateTimeOffset nowUtc, string correlationId, CancellationToken ct);
}
