using System.Data.Common;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public interface IDatabaseMigrationRunner
{
    Task ApplyAsync(DbConnection connection, DatabaseProvider provider, CancellationToken ct);
}
