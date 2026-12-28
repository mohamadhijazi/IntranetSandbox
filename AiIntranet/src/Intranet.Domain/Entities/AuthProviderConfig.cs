namespace Intranet.Domain.Entities;

public sealed class AuthProviderConfig
{
    public required Guid Id { get; init; }
    public required string Name { get; set; }
    public required string DisplayName { get; set; }
    public required string Type { get; set; }
    public string? Authority { get; set; }
    public string? ClientId { get; set; }
    public string? SecretRef { get; set; }
    public string? CallbackPath { get; set; }
    public bool Enabled { get; set; }
    public bool Managed { get; set; }
    public string? AuthorizationEndpoint { get; set; }
    public string? TokenEndpoint { get; set; }
    public string? UserInfoEndpoint { get; set; }
    public string? Scopes { get; set; }
    public bool IsDefault { get; set; }
    public bool AutoProvision { get; set; }
    public bool RequireVerifiedEmail { get; set; }
    public string? EmailClaim { get; set; }
    public string? SubjectClaim { get; set; }
    public string? Host { get; set; }
    public string? UserDnTemplate { get; set; }
    public string? TlsMode { get; set; }
    public int? Port { get; set; }
    public string? ServiceProviderEntityId { get; set; }
    public string? IdentityProviderEntityId { get; set; }
    public string? MetadataLocation { get; set; }
    public bool TrustEmailClaim { get; set; }
    public required DateTimeOffset CreatedUtc { get; init; }
}
