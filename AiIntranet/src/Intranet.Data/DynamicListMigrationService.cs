using System.Data.Common;
using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class DynamicListMigrationService(
    IDbConnectionFactory connections,
    IContentDatabaseRegistry databases,
    IEnumerable<IDbDialectAdapter> dialects,
    IListDefinitionStore lists,
    ListSchemaMetadataCache schemaCache,
    ISqliteWriteGate writeGate) : IDynamicListMigrationService
{
    public async Task CreateAsync(ListDefinition list, CancellationToken ct)
    {
        if (list.Fields.Select(field => field.InternalName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Fields.Count)
            throw new ArgumentException("List field identifiers must be unique.", nameof(list));
        var database = await databases.GetByIdAsync(list.ContentDatabaseId, ct)
            ?? throw new KeyNotFoundException("The list content database was not found.");
        if (!database.IsActive) throw new InvalidOperationException("The list content database is inactive.");
        var dialect = dialects.Single(item => item.Provider == database.Provider);
        var tableName = list.TableName;
        var quotedTable = SqlIdentifierValidator.ValidateAndQuote(dialect, tableName);
        var columns = new HashSet<string>(StringComparer.Ordinal) { "Id" };
        var definitions = new List<string> { $"{SqlIdentifierValidator.ValidateAndQuote(dialect, "Id")} {IdColumnType(database.Provider)} NOT NULL PRIMARY KEY" };
        foreach (var field in list.Fields.Where(field => field.Type != FieldType.Computed))
        {
            var columnName = ColumnName(field);
            if (!columns.Add(columnName)) throw new ArgumentException("Generated field identifiers collide.", nameof(list));
            var quotedColumn = SqlIdentifierValidator.ValidateAndQuote(dialect, columnName);
            definitions.Add($"{quotedColumn} {ColumnType(field, database.Provider)} NULL");
        }

        async Task CreateTable(CancellationToken token)
        {
            await using var connection = await connections.CreateContentConnectionAsync(database, token);
            // MySQL DDL commits implicitly, so a client transaction cannot protect these statements.
            await using var transaction = database.Provider == DatabaseProvider.MySql ? null : await connection.BeginTransactionAsync(token);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandTimeout = 60;
                command.CommandText = $"CREATE TABLE {quotedTable} ({string.Join(", ", definitions)})";
                await command.ExecuteNonQueryAsync(token);
            }
            foreach (var field in list.Fields.Where(field => field.Type != FieldType.Computed && (field.IsUnique || field.IsIndexed)))
            {
                var col = SqlIdentifierValidator.ValidateAndQuote(dialect, ColumnName(field));
                var indexName = $"ix_{list.Id.ToString("N")[..8]}_{field.Id.ToString("N")[..8]}";
                var quotedIndex = SqlIdentifierValidator.ValidateAndQuote(dialect, indexName);
                var unique = field.IsUnique ? "UNIQUE " : string.Empty;
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                var where = field.IsUnique && database.Provider == DatabaseProvider.SqlServer ? $" WHERE {col} IS NOT NULL" : "";
                command.CommandText = $"CREATE {unique}INDEX {quotedIndex} ON {quotedTable} ({col}){where}";
                command.CommandTimeout = 60;
                await command.ExecuteNonQueryAsync(token);
            }
            if (transaction is not null) await transaction.CommitAsync(token);
        }

        if (database.Provider == DatabaseProvider.Sqlite) await writeGate.RunAsync(async token => { await CreateTable(token); return true; }, ct);
        else await CreateTable(ct);
        await lists.SaveAsync(list, ct);
        schemaCache.Cache(new ListSchemaMetadata { ListId = list.Id, TableName = tableName, Columns = columns });
    }

    internal static async Task AlterAsync(DbConnection db, DbTransaction? tx, IDbDialectAdapter dialect,
        ListDefinition prior, ListDefinition list, CancellationToken ct)
    {
        var provider = dialect.Provider;
        string Quote(string key) => SqlIdentifierValidator.ValidateAndQuote(dialect, key);
        string Index(FieldDefinition f) => Quote($"ix_{list.Id.ToString("N")[..8]}_{f.Id.ToString("N")[..8]}");
        var table = Quote(prior.TableName);
        var statements = new List<string>();
        var mysql = new List<string>();
        void Alter(string clause)
        {
            if (provider == DatabaseProvider.MySql) mysql.Add(clause);
            else statements.Add($"ALTER TABLE {table} {clause}");
        }
        var old = prior.Fields.Where(f => f.Type != FieldType.Computed).ToDictionary(f => f.Id);
        var current = list.Fields.Where(f => f.Type != FieldType.Computed).ToDictionary(f => f.Id);
        bool IndexChanged(FieldDefinition f, FieldDefinition? other) => other is null ||
            f.IsUnique != other.IsUnique || f.IsIndexed != other.IsIndexed || ColumnType(f, provider) != ColumnType(other, provider);
        foreach (var f in old.Values)
        {
            var next = current.GetValueOrDefault(f.Id);
            var column = Quote(ColumnName(f));
            if ((f.IsUnique || f.IsIndexed) && IndexChanged(f, next))
            {
                if (provider == DatabaseProvider.MySql) Alter($"DROP INDEX {Index(f)}");
                else statements.Add($"DROP INDEX {Index(f)}" + (provider == DatabaseProvider.SqlServer ? $" ON {table}" : ""));
            }
            if (next is null) Alter($"DROP COLUMN {column}");
            else if (ColumnType(f, provider) != ColumnType(next, provider))
            {
                var type = ColumnType(next, provider);
                Alter(provider switch
                {
                    DatabaseProvider.Postgres => $"ALTER COLUMN {column} TYPE {type}",
                    DatabaseProvider.MySql => $"MODIFY COLUMN {column} {type} NULL",
                    _ => $"ALTER COLUMN {column} {type} NULL"
                });
            }
        }
        foreach (var f in current.Values)
        {
            var previous = old.GetValueOrDefault(f.Id);
            var column = Quote(ColumnName(f));
            if (previous is null) Alter($"ADD {column} {ColumnType(f, provider)} NULL");
            if (!(f.IsIndexed || f.IsUnique) || !IndexChanged(f, previous)) continue;
            var unique = f.IsUnique ? "UNIQUE " : "";
            var where = f.IsUnique && provider == DatabaseProvider.SqlServer ? $" WHERE {column} IS NOT NULL" : "";
            if (provider == DatabaseProvider.MySql) Alter($"ADD {unique}INDEX {Index(f)} ({column})");
            else statements.Add($"CREATE {unique}INDEX {Index(f)} ON {table} ({column}){where}");
        }
        if (mysql.Count > 0) statements.Add($"ALTER TABLE {table} {string.Join(", ", mysql)}");
        foreach (var sql in statements)
        {
            await using var command = db.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            command.CommandTimeout = 60;
            try { await command.ExecuteNonQueryAsync(ct); }
            catch (DbException ex) { throw new InvalidOperationException("Column changes failed. Check existing values for duplicate or oversized entries.", ex); }
        }
    }

    public static string ColumnName(FieldDefinition field) => "f_" + field.Id.ToString("N");

    private static string IdColumnType(DatabaseProvider provider) => provider switch
    {
        DatabaseProvider.Postgres => "UUID", DatabaseProvider.SqlServer => "UNIQUEIDENTIFIER",
        DatabaseProvider.MySql => "CHAR(36)", _ => "TEXT"
    };

    private static string ColumnType(FieldDefinition field, DatabaseProvider provider)
    {
        if (field.Type is FieldType.MultiChoice or FieldType.MultiLookup or FieldType.Taxonomy or FieldType.JsonBlock or FieldType.MediaReference or FieldType.Hyperlink)
            return provider switch { DatabaseProvider.Postgres => "JSONB", DatabaseProvider.MySql => "JSON", DatabaseProvider.SqlServer => "NVARCHAR(MAX)", _ => "TEXT" };
        if (field.Type is FieldType.Number) return provider switch { DatabaseProvider.Sqlite => "NUMERIC", _ => "DECIMAL(18,4)" };
        if (field.Type is FieldType.Boolean) return provider switch { DatabaseProvider.SqlServer => "BIT", DatabaseProvider.Sqlite => "INTEGER", _ => "BOOLEAN" };
        if (field.Type is FieldType.Date or FieldType.DateTime) return provider switch { DatabaseProvider.Postgres => "TIMESTAMPTZ", DatabaseProvider.SqlServer => "DATETIMEOFFSET", DatabaseProvider.MySql => "DATETIME(6)", _ => "TEXT" };
        if (field.Type is FieldType.Lookup or FieldType.PeoplePicker or FieldType.GroupPicker) return provider switch { DatabaseProvider.Postgres => "UUID", DatabaseProvider.SqlServer => "UNIQUEIDENTIFIER", DatabaseProvider.MySql => "CHAR(36)", _ => "TEXT" };
        if (field.Type is FieldType.SingleLineText or FieldType.Choice or FieldType.Slug or FieldType.Hyperlink)
            return provider switch { DatabaseProvider.SqlServer => $"NVARCHAR({Math.Clamp(field.MaxLength ?? 500, 1, 4000)})", DatabaseProvider.Postgres or DatabaseProvider.MySql => $"VARCHAR({Math.Clamp(field.MaxLength ?? 500, 1, 4000)})", _ => "TEXT" };
        return provider == DatabaseProvider.SqlServer ? "NVARCHAR(MAX)" : "TEXT";
    }
}
