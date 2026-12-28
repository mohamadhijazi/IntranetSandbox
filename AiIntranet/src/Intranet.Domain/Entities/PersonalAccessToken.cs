namespace Intranet.Domain.Entities;

public sealed class PersonalAccessToken
{
    public required Guid Id { get; init; }
    public string? OwnerUserId { get; init; }
    public string? ServiceAccountId { get; init; }
    public required string Prefix { get; init; }
    public required string TokenHash { get; init; }
    public required string Scopes { get; init; }
    public Guid? SiteId { get; init; }
    public DateTimeOffset? ExpiresUtc { get; init; }
    public DateTimeOffset? RevokedUtc { get; set; }
}
