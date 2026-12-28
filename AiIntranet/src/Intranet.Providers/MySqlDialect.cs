using System.Data.Common;
using Intranet.Data.Abstractions;
using Intranet.Domain.Enums;
using MySqlConnector;

namespace Intranet.Providers;

public sealed class MySqlDialect : DbDialectAdapterBase
{
    protected override string IdentifierQuote => "`";
    public override DatabaseProvider Provider => DatabaseProvider.MySql;
    public override DbProviderFactory ProviderFactory => MySqlConnectorFactory.Instance;
    public override string BinaryColumnType => "LONGBLOB";
    public override string JsonColumnType => "JSON";
    public override string PaginationClause => "LIMIT @Take OFFSET @Skip";
    public override void ClearPool(DbConnection connection) => MySqlConnection.ClearPool((MySqlConnection)connection);
}
