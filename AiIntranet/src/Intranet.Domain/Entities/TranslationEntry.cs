namespace Intranet.Domain.Entities;

public sealed class TranslationEntry
{
    public required string Key { get; init; }
    public required string Locale { get; init; }
    public required string Value { get; init; }
    public Guid? SiteId { get; init; }
    public DateTimeOffset UpdatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
