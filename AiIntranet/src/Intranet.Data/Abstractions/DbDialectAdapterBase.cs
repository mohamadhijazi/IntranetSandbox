using System.Data.Common;
using System.Text.RegularExpressions;

namespace Intranet.Data.Abstractions;

public abstract class DbDialectAdapterBase : IDbDialectAdapter
{
    protected abstract string IdentifierQuote { get; }

    public abstract Domain.Enums.DatabaseProvider Provider { get; }
    public abstract DbProviderFactory ProviderFactory { get; }
    public abstract string BinaryColumnType { get; }
    public abstract string JsonColumnType { get; }
    public abstract string PaginationClause { get; }

    public virtual string QuoteIdentifier(string identifier)
    {
        if (!Regex.IsMatch(identifier, "^[a-zA-Z_][a-zA-Z0-9_]{0,62}$", RegexOptions.CultureInvariant))
        {
            throw new ArgumentException("Database identifiers must use the registered identifier format.", nameof(identifier));
        }

        return $"{IdentifierQuote}{identifier}{IdentifierQuote}";
    }

    public abstract void ClearPool(DbConnection connection);
}
