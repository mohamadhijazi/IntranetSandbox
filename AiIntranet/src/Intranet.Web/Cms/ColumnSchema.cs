using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intranet.Application;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public static class ColumnSchema
{
    public static async Task<List<FieldDefinition>> BuildAsync(Guid id, FieldDefinition[] fields, SiteScope scope,
        IListDefinitionStore lists, IPermissionEvaluator permissions, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Id", "_version", "_status", "_path" };
        var result = new List<FieldDefinition>();
        if (fields.Length > 128) throw new ValidationException("Use at most 128 fields.");
        foreach (var field in fields)
        {
            if (field is null || !Regex.IsMatch(field.InternalName ?? "", @"\A[A-Za-z_][A-Za-z_0-9]{0,62}\z") || !names.Add(field.InternalName!))
                throw new ValidationException("Column keys must be unique identifiers. Id is reserved.");
            if (!Enum.IsDefined(field.Type) || !Enum.IsDefined(field.RichTextOutputFormat) ||
                field.NumberSubtype is { } subtype && !Enum.IsDefined(subtype) || field.Min > field.Max ||
                field.MinLength < 0 || field.MaxLength is < 1 or > 1000000 || field.MinLength > field.MaxLength ||
                field.Type is FieldType.SingleLineText && field.MaxLength > 4000)
                throw new ValidationException($"Invalid type or range for {field.InternalName}.");
            if (field.RegexPattern is { Length: > 0 } regex)
                _ = new Regex(regex, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150));
            if (field.Type == FieldType.Number && field.NumberSubtype == NumberSubtype.Currency &&
                !Regex.IsMatch(field.CurrencyCode ?? "", @"\A[A-Za-z]{3}\z"))
                throw new ValidationException("Supply a three-letter currency code.");
            if ((field.IsIndexed || field.IsUnique) && field.Type is not (FieldType.SingleLineText or FieldType.Number or FieldType.Slug or FieldType.Choice or FieldType.Boolean or FieldType.Date or FieldType.DateTime or FieldType.PeoplePicker or FieldType.GroupPicker or FieldType.Lookup))
                throw new ValidationException("Only scalar columns can be indexed or unique.");
            try
            {
                if (JsonSerializer.Deserialize<JsonElement>(field.ValidationRulesJson).ValueKind != JsonValueKind.Object ||
                    field.JsonSchema is not null && JsonSerializer.Deserialize<JsonElement>(field.JsonSchema).ValueKind != JsonValueKind.Object)
                    throw new JsonException();
                if (field.Type is FieldType.Choice or FieldType.MultiChoice)
                {
                    var options = JsonSerializer.Deserialize<string[]>(field.AllowedChoicesJson);
                    if (options is not { Length: > 0 } || options.Any(string.IsNullOrWhiteSpace) || options.Distinct().Count() != options.Length)
                        throw new ValidationException("Supply at least one distinct, non-empty choice.");
                }
                if (field.Type is FieldType.Lookup or FieldType.MultiLookup)
                {
                    if (field.TargetListId is not Guid targetId || await lists.GetByIdAsync(targetId, ct) is not { } target ||
                        target.SiteId != scope.Site.Id || !await permissions.AuthorizeAsync(scope.Actor, target.Id, PermissionMask.ViewPublished, ct))
                        throw new ValidationException("Choose a readable lookup list in the site collection.");
                    var display = field.DisplayField ?? target.Fields.FirstOrDefault()?.InternalName;
                    var extra = JsonSerializer.Deserialize<string[]>(field.ExtraFieldsJson) ?? [];
                    if (target.Fields.All(f => f.InternalName != display) || extra.Any(key => target.Fields.All(f => f.InternalName != key)))
                        throw new ValidationException("The lookup display field does not exist.");
                    result.Add(field with { Id = Guid.NewGuid(), ListId = id, TargetSiteId = target.SiteId,
                        TargetContentDatabaseId = target.ContentDatabaseId.ToString(), DisplayField = display, DisplayOrder = result.Count });
                    continue;
                }
            }
            catch (JsonException) { throw new ValidationException($"Invalid JSON settings for {field.InternalName}."); }
            if (field.Type == FieldType.Computed)
            {
                var sample = result.ToDictionary(f => f.InternalName, _ => JsonSerializer.SerializeToElement(1));
                _ = new ComputedFieldEvaluator().Evaluate(field.ComputedExpression ?? "", sample);
            }
            result.Add(field with { Id = Guid.NewGuid(), ListId = id, DisplayOrder = result.Count });
        }
        return result;
    }
}
