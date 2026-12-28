using System.Data.Common;
using Intranet.Data.Abstractions;
using Intranet.Domain.Enums;
using Microsoft.Data.SqlClient;

namespace Intranet.Providers;

public sealed class SqlServerDialect : DbDialectAdapterBase
{
    protected override string IdentifierQuote => "[";
    public override DatabaseProvider Provider => DatabaseProvider.SqlServer;
    public override DbProviderFactory ProviderFactory => SqlClientFactory.Instance;
    public override string BinaryColumnType => "VARBINARY(MAX)";
    public override string JsonColumnType => "NVARCHAR(MAX)";
    public override string PaginationClause => "OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY";
    public override string QuoteIdentifier(string identifier)
    {
        var quoted = base.QuoteIdentifier(identifier);
        return quoted[..^1] + "]";
    }

    public override void ClearPool(DbConnection connection) => SqlConnection.ClearPool((SqlConnection)connection);
}
