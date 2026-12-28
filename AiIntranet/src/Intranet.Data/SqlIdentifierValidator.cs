using System.Text.RegularExpressions;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public static partial class SqlIdentifierValidator
{
    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "AUTHORIZATION", "BACKUP", "BEGIN",
        "BETWEEN", "BOTH", "BREAK", "BROWSE", "BULK", "BY", "CASCADE", "CASE", "CAST", "CHECK",
        "CHECKPOINT", "CLOSE", "CLUSTERED", "COALESCE", "COLLATE", "COLUMN", "COMMIT", "COMPUTE",
        "CONSTRAINT", "CONTAINS", "CONTAINSTABLE", "CONTINUE", "CONVERT", "CREATE", "CROSS", "CURRENT",
        "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "CURSOR", "DATABASE", "DBCC",
        "DEALLOCATE", "DECLARE", "DEFAULT", "DELETE", "DENY", "DESC", "DISK", "DISTINCT", "DISTRIBUTED",
        "DOUBLE", "DROP", "DUMP", "ELSE", "END", "ERRLVL", "ESCAPE", "EXCEPT", "EXEC", "EXECUTE",
        "EXISTS", "EXIT", "EXTERNAL", "FETCH", "FILE", "FILLFACTOR", "FOR", "FOREIGN", "FREETEXT",
        "FREETEXTTABLE", "FROM", "FULL", "FUNCTION", "GOTO", "GRANT", "GROUP", "HAVING", "IDENTITY",
        "IDENTITY_INSERT", "IDENTITYCOL", "IF", "IN", "INDEX", "INNER", "INSERT", "INTERSECT", "INTO",
        "IS", "JOIN", "KEY", "KILL", "LEFT", "LIKE", "LINENO", "LOAD", "MERGE", "NATIONAL", "NOCHECK",
        "NONCLUSTERED", "NOT", "NULL", "NULLIF", "OF", "OFF", "OFFSETS", "ON", "OPEN", "OPENDATASOURCE",
        "OPENQUERY", "OPENROWSET", "OPENXML", "OPTION", "OR", "ORDER", "OUTER", "OVER", "PERCENT",
        "PIVOT", "PLAN", "PRECISION", "PRIMARY", "PRINT", "PROC", "PROCEDURE", "PUBLIC", "RAISERROR",
        "READ", "READTEXT", "RECONFIGURE", "REFERENCES", "REPLICATION", "RESTORE", "RESTRICT", "RETURN",
        "REVERT", "REVOKE", "RIGHT", "ROLLBACK", "ROWCOUNT", "ROWGUIDCOL", "RULE", "SAVE", "SCHEMA",
        "SECURITYAUDIT", "SELECT", "SESSION_USER", "SET", "SETUSER", "SHUTDOWN", "SOME", "STATISTICS",
        "SYSTEM_USER", "TABLE", "TABLESAMPLE", "TEXTSIZE", "THEN", "TO", "TOP", "TRAN", "TRANSACTION",
        "TRIGGER", "TRUNCATE", "TRY_CONVERT", "TSEQUAL", "UNION", "UNIQUE", "UNPIVOT", "UPDATE", "UPDATETEXT",
        "USE", "USER", "VALUES", "VARYING", "VIEW", "WAITFOR", "WHEN", "WHERE", "WHILE", "WITH", "WRITETEXT"
    };

    public static string ValidateAndQuote(IDbDialectAdapter dialect, string identifier)
    {
        ArgumentNullException.ThrowIfNull(dialect);
        if (string.IsNullOrWhiteSpace(identifier) || !IdentifierPattern().IsMatch(identifier) || ReservedKeywords.Contains(identifier))
        {
            throw new ArgumentException("The SQL identifier is invalid or reserved.", nameof(identifier));
        }

        return dialect.QuoteIdentifier(identifier);
    }

    public static string ValidateTableAndQuote(IDbDialectAdapter dialect, ListSchemaMetadata metadata, string requestedTable)
    {
        if (!string.Equals(metadata.TableName, requestedTable, StringComparison.Ordinal))
        {
            throw new ArgumentException("The table is not registered for this list.", nameof(requestedTable));
        }

        return ValidateAndQuote(dialect, requestedTable);
    }

    public static string ValidateColumnAndQuote(IDbDialectAdapter dialect, ListSchemaMetadata metadata, string requestedColumn)
    {
        if (!metadata.Columns.Contains(requestedColumn, StringComparer.Ordinal))
        {
            throw new ArgumentException("The column is not registered for this list.", nameof(requestedColumn));
        }

        return ValidateAndQuote(dialect, requestedColumn);
    }

    [GeneratedRegex("^[a-zA-Z_][a-zA-Z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();
}
