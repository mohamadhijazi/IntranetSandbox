using System.Data.Common;
using Intranet.Domain.Enums;

namespace Intranet.Data.Abstractions;

public interface IDbDialectAdapter
{
    DatabaseProvider Provider { get; }
    DbProviderFactory ProviderFactory { get; }
    string BinaryColumnType { get; }
    string JsonColumnType { get; }
    string QuoteIdentifier(string identifier);
    string PaginationClause { get; }
    void ClearPool(DbConnection connection);
}
