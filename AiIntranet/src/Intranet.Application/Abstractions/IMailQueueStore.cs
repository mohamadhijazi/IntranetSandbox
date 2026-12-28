using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IMailQueueStore
{
    Task SaveAsync(MailQueueEntry entry, CancellationToken cancellationToken);
    Task<MailQueueEntry?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<MailQueueEntry>> GetDueAsync(DateTimeOffset nowUtc, int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<MailQueueEntry>> GetRecentAsync(int take, CancellationToken cancellationToken);
    Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken);
}

public interface IMailDispatchService
{
    Task ProcessBatchAsync(CancellationToken cancellationToken);
}
