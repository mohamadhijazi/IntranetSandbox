using System.Data.Common;
using Intranet.Data.Abstractions;
using Intranet.Domain.Enums;
using Microsoft.Data.Sqlite;

namespace Intranet.Providers;

public sealed class SqliteDialect : DbDialectAdapterBase
{
    protected override string IdentifierQuote => "\"";
    public override DatabaseProvider Provider => DatabaseProvider.Sqlite;
    public override DbProviderFactory ProviderFactory => SqliteFactory.Instance;
    public override string BinaryColumnType => "BLOB";
    public override string JsonColumnType => "TEXT";
    public override string PaginationClause => "LIMIT @Take OFFSET @Skip";
    public override void ClearPool(DbConnection connection) => SqliteConnection.ClearPool((SqliteConnection)connection);
}
