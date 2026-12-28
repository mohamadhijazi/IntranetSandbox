using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed record FieldDefinition
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string? Label { get; init; }
    public Guid? ListId { get; init; }
    public required string InternalName { get; init; }
    public required FieldType Type { get; init; }
    public bool IsRequired { get; init; }
    public string? DefaultValue { get; init; }
    public bool IsUnique { get; init; }
    public bool IsIndexed { get; init; }
    public string ValidationRulesJson { get; init; } = "{}";
    public string LocalizedLabelsJson { get; init; } = "{}";
    public int DisplayOrder { get; init; }
    public int? MaxLength { get; init; }
    public int? MinLength { get; init; }
    public string? RegexPattern { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public NumberSubtype? NumberSubtype { get; init; }
    public string? CurrencyCode { get; init; }
    public string AllowedChoicesJson { get; init; } = "[]";
    public string? TargetContentDatabaseId { get; init; }
    public Guid? TargetSiteId { get; init; }
    public Guid? TargetListId { get; init; }
    public string? DisplayField { get; init; }
    public string ExtraFieldsJson { get; init; } = "[]";
    public RichTextOutputFormat RichTextOutputFormat { get; init; } = RichTextOutputFormat.Html;
    public string? JsonSchema { get; init; }
    public string? ComputedExpression { get; init; }
    public bool GenerateSlugWhenBlank { get; init; }
}
