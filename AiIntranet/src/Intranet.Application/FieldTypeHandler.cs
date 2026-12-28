using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application;

public sealed class FieldTypeHandler(FieldType type, IFieldReferenceValidator references) : IFieldTypeHandler
{
    private static readonly Regex DangerousTag = new("<(script|style|iframe|object|embed|form)[^>]*>[\\s\\S]*?</\\1\\s*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex SlugPattern = new("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    public FieldType Handles => type;

    public async Task<FieldValidationResult> ValidateAsync(FieldDefinition definition, JsonElement? value,
        IReadOnlyDictionary<string, JsonElement> row, Guid siteId, Guid userId, CancellationToken ct)
    {
        if (type == FieldType.Computed) return value is null ? Valid(null) : Invalid("READ_ONLY", "Computed fields cannot be set by API clients.");
        if (type == FieldType.Slug && definition.GenerateSlugWhenBlank && string.IsNullOrWhiteSpace(value?.ToString()) && row.TryGetValue("Title", out var source))
            value = JsonSerializer.SerializeToElement(Slugify(source.ToString()));
        if (value is null || value.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            if (definition.DefaultValue is { Length: > 0 } fallback)
            {
                if (type is FieldType.Boolean or FieldType.MultiChoice or FieldType.MultiLookup or FieldType.JsonBlock or FieldType.MediaReference or FieldType.Hyperlink or FieldType.Taxonomy)
                {
                    try { value = JsonSerializer.Deserialize<JsonElement>(fallback); }
                    catch (JsonException) { return Invalid("DEFAULT", "The default value is invalid JSON."); }
                }
                else value = JsonSerializer.SerializeToElement(fallback);
            }
            else return definition.IsRequired ? Invalid("REQUIRED", "A value is required.") : Valid(null);
        }
        var input = value.Value;
        if (definition.IsRequired && (input.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(input.GetString()) ||
            input.ValueKind == JsonValueKind.Array && input.GetArrayLength() == 0 || input.ValueKind == JsonValueKind.Null))
            return Invalid("REQUIRED", "A value is required.");
        switch (type)
        {
            case FieldType.SingleLineText:
            case FieldType.MultiLineText:
            {
                var text = input.ValueKind == JsonValueKind.String ? input.GetString() ?? string.Empty : input.ToString();
                text = text.Trim();
                if (definition.MinLength is { } min && text.Length < min || definition.MaxLength is { } max && text.Length > max)
                    return Invalid("LENGTH", "Text length is outside the configured range.");
                if (definition.RegexPattern is { Length: > 0 } pattern && !Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150)))
                    return Invalid("FORMAT", "Text does not match the configured format.");
                return Valid(JsonSerializer.SerializeToElement(text));
            }
            case FieldType.RichText:
            {
                if (input.ValueKind != JsonValueKind.String) return Invalid("RICH_TEXT", "Rich text must be a string.");
                var text = input.GetString() ?? string.Empty;
                return Valid(JsonSerializer.SerializeToElement(NormalizeRichText(text, definition.RichTextOutputFormat)));
            }
            case FieldType.Number:
            {
                if (!decimal.TryParse(input.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ||
                    definition.Min is { } min && number < min || definition.Max is { } max && number > max ||
                    definition.NumberSubtype == NumberSubtype.Integer && decimal.Truncate(number) != number ||
                    definition.NumberSubtype == NumberSubtype.Percentage && (number < 0 || number > 100) ||
                    definition.NumberSubtype == NumberSubtype.Currency && (definition.CurrencyCode?.Length != 3 || !definition.CurrencyCode.All(char.IsAsciiLetter)))
                    return Invalid("NUMBER", "Number is invalid or outside the configured range.");
                return Valid(JsonSerializer.SerializeToElement(number));
            }
            case FieldType.Boolean:
                return input.ValueKind is JsonValueKind.True or JsonValueKind.False ? Valid(input.Clone()) : Invalid("BOOLEAN", "Value must be true or false.");
            case FieldType.Date:
                return input.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(input.GetString(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? Valid(input.Clone()) : Invalid("DATE", "Use YYYY-MM-DD.");
            case FieldType.DateTime:
            {
                if (input.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(input.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                    type == FieldType.DateTime && !Regex.IsMatch(input.GetString()!, "(?:Z|[+-][0-9]{2}:[0-9]{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    return Invalid("DATE", "Date value must use ISO-8601 format with a timezone.");
                return Valid(JsonSerializer.SerializeToElement(date.ToUniversalTime().ToString(type == FieldType.Date ? "yyyy-MM-dd" : "O", CultureInfo.InvariantCulture)));
            }
            case FieldType.Choice:
            case FieldType.MultiChoice:
            {
                var choices = JsonSerializer.Deserialize<HashSet<string>>(definition.AllowedChoicesJson) ?? [];
                if (type == FieldType.MultiChoice && input.ValueKind != JsonValueKind.Array || type == FieldType.Choice && input.ValueKind != JsonValueKind.String)
                    return Invalid("CHOICE", "Choice value has an invalid shape.");
                if (type == FieldType.MultiChoice && input.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
                    return Invalid("CHOICE", "Choose valid options.");
                var selected = type == FieldType.Choice
                    ? [input.GetString() ?? string.Empty]
                    : input.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToArray();
                if (!selected.All(choices.Contains)) return Invalid("CHOICE", "Selection contains an unsupported option.");
                return type == FieldType.Choice
                    ? Valid(JsonSerializer.SerializeToElement(selected[0]))
                    : Valid(JsonSerializer.SerializeToElement(selected));
            }
            case FieldType.Lookup:
            case FieldType.MultiLookup:
            case FieldType.PeoplePicker:
            case FieldType.GroupPicker:
            case FieldType.MediaReference:
                return await references.IsValidReferenceAsync(definition, input, siteId, userId, ct)
                    ? Valid(input.Clone()) : Invalid("REFERENCE", "The selected reference is missing, inactive, or inaccessible.");
            case FieldType.Hyperlink:
            {
                if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("url", out var urlElement)) return Invalid("URL", "Hyperlink requires a URL object.");
                if (urlElement.ValueKind != JsonValueKind.String) return Invalid("URL", "A URL is required.");
                var url = urlElement.GetString() ?? string.Empty;
                var safe = url.StartsWith('/') && !url.StartsWith("//") && !url.Contains('\\') || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is ("http" or "https");
                return safe ? Valid(input.Clone()) : Invalid("URL", "Only relative, HTTP, and HTTPS links are allowed.");
            }
            case FieldType.Slug:
            {
                if (input.ValueKind != JsonValueKind.String) return Invalid("SLUG", "Use a text slug.");
                var slug = input.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(slug) && definition.GenerateSlugWhenBlank && row.TryGetValue("Title", out var title))
                    slug = Slugify(title.ToString());
                return SlugPattern.IsMatch(slug) ? Valid(JsonSerializer.SerializeToElement(slug)) : Invalid("SLUG", "Slug format is invalid.");
            }
            case FieldType.Taxonomy:
                return input.ValueKind == JsonValueKind.Array && input.EnumerateArray().All(value => value.ValueKind == JsonValueKind.String)
                    ? Valid(input.Clone()) : Invalid("TAXONOMY", "Taxonomy value must be an array of term IDs.");
            case FieldType.JsonBlock:
                return ValidateJsonBlock(input, definition.JsonSchema) ? Valid(input.Clone()) : Invalid("JSON_SCHEMA", "JSON block does not match the configured schema.");
            default:
                return Invalid("FIELD_TYPE", "Field type is not supported.");
        }
    }

    private static FieldValidationResult Valid(JsonElement? value) => new(true, value, null, null);
    private static FieldValidationResult Invalid(string code, string message) => new(false, null, code, message);
    private static string Slugify(string source)
    {
        var normalized = source.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(character)) builder.Append(char.ToLowerInvariant(character));
            else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
        }
        return builder.ToString().Trim('-');
    }

    private static string NormalizeRichText(string source, RichTextOutputFormat format)
    {
        if (format == RichTextOutputFormat.Markdown) return source;
        var safeHtml = DangerousTag.Replace(source, string.Empty);
        safeHtml = Regex.Replace(safeHtml, "\\s+on[a-z]+\\s*=\\s*(\"[^\"]*\"|'[^']*'|[^\\s>]+)", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        safeHtml = Regex.Replace(safeHtml, "(href|src)\\s*=\\s*(['\"]?)\\s*(javascript|data):[^'\"\\s>]*\\2", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        safeHtml = Regex.Replace(safeHtml, "<(?!/?(?:p|br|strong|em|u|ul|ol|li|a|blockquote|code|h[1-6])(?:\\s|>|/))[^>]*>", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return format == RichTextOutputFormat.Ast
            ? JsonSerializer.Serialize(new { type = "document", text = WebUtility.HtmlDecode(Regex.Replace(safeHtml, "<[^>]+>", " ")) })
            : safeHtml;
    }

    private static bool ValidateJsonBlock(JsonElement value, string? schema)
    {
        if (schema is null) return true;
        try
        {
            using var schemaDocument = JsonDocument.Parse(schema);
            var root = schemaDocument.RootElement;
            if (root.TryGetProperty("type", out var type) && type.GetString() is "array" && value.ValueKind != JsonValueKind.Array) return false;
            if (root.TryGetProperty("type", out type) && type.GetString() == "object" && value.ValueKind != JsonValueKind.Object) return false;
            if (root.TryGetProperty("required", out var required) && value.ValueKind == JsonValueKind.Object)
                foreach (var property in required.EnumerateArray()) if (!value.TryGetProperty(property.GetString()!, out _)) return false;
            return true;
        }
        catch (JsonException) { return false; }
    }
}
