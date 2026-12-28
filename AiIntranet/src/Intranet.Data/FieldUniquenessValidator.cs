using Intranet.Domain.Enums;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class FieldUniquenessValidator(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
    IEnumerable<IDbDialectAdapter> dialects) : IFieldUniquenessValidator
{
    public async Task<bool> IsUniqueAsync(ListDefinition list, FieldDefinition field, System.Text.Json.JsonElement value,
        Guid? excludeItemId, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(list.ContentDatabaseId, ct) ?? throw new KeyNotFoundException("List content database not found.");
        var dialect = dialects.Single(item => item.Provider == database.Provider);
        var column = DynamicListMigrationService.ColumnName(field);
        var metadata = new ListSchemaMetadata { ListId = list.Id, TableName = list.TableName,
            Columns = new HashSet<string>(list.Fields.Where(item => item.Type != Intranet.Domain.Enums.FieldType.Computed).Select(DynamicListMigrationService.ColumnName).Append("Id"), StringComparer.Ordinal) };
        var tableSql = SqlIdentifierValidator.ValidateTableAndQuote(dialect, metadata, list.TableName);
        var columnSql = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, column);
        var idSql = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, "Id");
        object? dbValue = value.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String when field.Type is FieldType.Date or FieldType.DateTime =>
                DateTimeOffset.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal).ToUniversalTime(),
            System.Text.Json.JsonValueKind.String when field.Type is FieldType.PeoplePicker or FieldType.GroupPicker or FieldType.Lookup => Guid.Parse(value.GetString()!),
            System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => value.GetBoolean(),
            System.Text.Json.JsonValueKind.String => value.GetString(),
            System.Text.Json.JsonValueKind.Number => value.GetDecimal(),
            _ => value.GetRawText()
        };
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        var sql = $"SELECT COUNT(1) FROM {tableSql} WHERE {columnSql} = @Value";
        if (excludeItemId.HasValue) sql += $" AND {idSql} <> @ExcludeId";
        var count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(sql,
            new { Value = dbValue, ExcludeId = excludeItemId }, cancellationToken: ct));
        return count == 0;
    }
}
