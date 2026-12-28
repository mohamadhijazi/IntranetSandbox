using System.Data.Common;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IOutboxStore
{
    Task AddAsync(DbConnection connection, DbTransaction transaction, OutboxMessage message, CancellationToken ct);
}
