namespace Intranet.Domain.Entities;

public sealed class UserEntity
{
    public required Guid Id { get; init; }
    public required string UserName { get; set; }
    public required string NormalizedUserName { get; set; }
    public string? Email { get; set; }
    public string? PasswordHash { get; set; }
    public List<string> Roles { get; set; } = [];
    public Dictionary<string, string> ExternalLogins { get; set; } = new(StringComparer.Ordinal);
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedUtc { get; init; }
}
