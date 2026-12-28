using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IErrorRecordStore
{
    Task SaveAsync(ErrorRecord record, CancellationToken ct);
    Task<IReadOnlyList<ErrorRecord>> GetErrorRecordsAsync(string? correlationId, DateTimeOffset? from,
        DateTimeOffset? to, int page, int pageSize, CancellationToken ct);
}
