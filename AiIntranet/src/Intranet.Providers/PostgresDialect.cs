using System.Data.Common;
using Intranet.Data.Abstractions;
using Intranet.Domain.Enums;
using Npgsql;

namespace Intranet.Providers;

public sealed class PostgresDialect : DbDialectAdapterBase
{
    protected override string IdentifierQuote => "\"";
    public override DatabaseProvider Provider => DatabaseProvider.Postgres;
    public override DbProviderFactory ProviderFactory => NpgsqlFactory.Instance;
    public override string BinaryColumnType => "BYTEA";
    public override string JsonColumnType => "JSONB";
    public override string PaginationClause => "LIMIT @Take OFFSET @Skip";
    public override void ClearPool(DbConnection connection) => NpgsqlConnection.ClearPool((NpgsqlConnection)connection);
}
