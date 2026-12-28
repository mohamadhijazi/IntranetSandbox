using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class DapperErrorRecordStore(CoreDbContext coreDbContext) : IErrorRecordStore
{
    public Task SaveAsync(ErrorRecord record, CancellationToken ct) =>
        coreDbContext.AddErrorRecordAsync(record, ct);

    public Task<IReadOnlyList<ErrorRecord>> GetErrorRecordsAsync(string? correlationId, DateTimeOffset? from,
        DateTimeOffset? to, int page, int pageSize, CancellationToken ct) =>
        coreDbContext.GetErrorRecordsAsync(correlationId, from, to, page, pageSize, ct);
}
