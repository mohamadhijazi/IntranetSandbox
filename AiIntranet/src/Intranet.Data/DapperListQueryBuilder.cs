using System.Data;
using System.Data.Common;
using Dapper;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;
using System.Text.Json;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public static class DapperListQueryBuilder
{
    public static CommandDefinition BuildPublishedPage(IDbDialectAdapter dialect, ListDefinition list,
        ListSchemaMetadata metadata, IReadOnlyList<ListQueryFilter> filters, IReadOnlyList<ListQuerySort> sorts,
        int take, int skip, int commandTimeoutSeconds, CancellationToken ct)
    {
        if (take is < 1 or > 500 || skip < 0) throw new ArgumentOutOfRangeException(nameof(take));
        var table = SqlIdentifierValidator.ValidateTableAndQuote(dialect, metadata, list.TableName);
        if (filters.Count > 20 || sorts.Count > 10) throw new ArgumentOutOfRangeException(nameof(filters));
        var parameters = new DynamicParameters();
        parameters.Add("ListId", list.Id);
        var predicates = new List<string> { "i.ListId = @ListId", "i.CurrentPublishedVersionId IS NOT NULL", $"i.PublishStatus <> {(int)ListPublishStatus.Archived}" };
        var index = 0;
        foreach (var filter in filters)
        {
            var definition = list.Fields.SingleOrDefault(field => string.Equals(field.InternalName, filter.Field, StringComparison.Ordinal))
                ?? throw new ArgumentException("The filter field is not registered.", nameof(filters));
            var column = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, DynamicListMigrationService.ColumnName(definition));
            var parameter = "Filter" + index++;
            var comparison = filter.Operator switch
            {
                "eq" => "=", "ne" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", "lte" => "<=", "contains" => "LIKE",
                _ => throw new ArgumentException("Filter operator is unsupported.", nameof(filters))
            };
            object? value = filter.Value.ValueKind switch
            {
                JsonValueKind.String => filter.Value.GetString(),
                JsonValueKind.Number => filter.Value.GetDecimal(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new ArgumentException("Filter values must be scalar.", nameof(filters))
            };
            if (filter.Operator == "contains") value = "%" + value + "%";
            if (filter.Operator == "contains" && definition.Type is not (FieldType.SingleLineText or FieldType.MultiLineText or FieldType.RichText or FieldType.Choice or FieldType.Slug))
                throw new ArgumentException("Contains filters require a text field.", nameof(filters));
            if ((definition.Type is FieldType.Date or FieldType.DateTime) && value is string dateValue && DateTimeOffset.TryParse(dateValue, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
                value = date.ToUniversalTime();
            if (definition.Type is FieldType.Lookup or FieldType.PeoplePicker or FieldType.GroupPicker)
            {
                if (!Guid.TryParse(value?.ToString(), out var id)) throw new ArgumentException("Invalid reference filter.");
                parameters.Add(parameter, id);
            }
            else parameters.Add(parameter, value, DbTypeFor(definition.Type));
            predicates.Add($"t.{column} {comparison} @{parameter}");
        }

        var order = new List<string>();
        foreach (var sort in sorts)
        {
            var definition = list.Fields.SingleOrDefault(field => string.Equals(field.InternalName, sort.Field, StringComparison.Ordinal))
                ?? throw new ArgumentException("The sort field is not registered.", nameof(sorts));
            var column = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, DynamicListMigrationService.ColumnName(definition));
            var direction = sort.Descending ? "DESC" : "ASC";
            order.Add($"t.{column} {direction}");
        }
        if (order.Count == 0) order.Add("t." + SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, "Id") + " ASC");
        parameters.Add("Take", take, DbType.Int32);
        parameters.Add("Skip", skip, DbType.Int32);
        var sql = $"SELECT t.* FROM {table} t INNER JOIN ListItems i ON i.Id = t.{SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, "Id")} WHERE {string.Join(" AND ", predicates)} ORDER BY {string.Join(", ", order)} {dialect.PaginationClause}";
        return new CommandDefinition(sql, parameters, commandTimeout: commandTimeoutSeconds, cancellationToken: ct);
    }

    public static CommandDefinition BuildEqualsFilter(
        IDbDialectAdapter dialect,
        ListSchemaMetadata metadata,
        string requestedTable,
        string requestedColumn,
        object? value,
        DbType valueType,
        int commandTimeoutSeconds,
        CancellationToken ct,
        DbTransaction? transaction = null)
    {
        var table = SqlIdentifierValidator.ValidateTableAndQuote(dialect, metadata, requestedTable);
        var column = SqlIdentifierValidator.ValidateColumnAndQuote(dialect, metadata, requestedColumn);
        var parameters = new DynamicParameters();
        parameters.Add("Value", value, dbType: valueType);

        var sql = $"SELECT * FROM {table} WHERE {column} = @Value";
        return new CommandDefinition(sql, parameters, transaction, commandTimeoutSeconds, cancellationToken: ct);
    }

    private static DbType DbTypeFor(FieldType type) => type switch
    {
        FieldType.Number => DbType.Decimal,
        FieldType.Boolean => DbType.Boolean,
        FieldType.Date or FieldType.DateTime => DbType.DateTimeOffset,
        _ => DbType.String
    };
}
