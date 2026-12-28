namespace Intranet.Domain.Entities;

public sealed class SiteCollection
{
    public required Guid Id { get; init; }
    public required string Slug { get; init; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public required Guid ContentDatabaseId { get; init; }
    public string DefaultLocale { get; init; } = "en-US";
    public string EnabledLocalesJson { get; init; } = "[\"en-US\"]";
    public string CorsAllowedOriginsJson { get; init; } = "[]";
    public bool AllowPublicPublishedRead { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
}
