using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Intranet.Domain.Entities;
using Intranet.Security;
using Intranet.Web.Security;

namespace Intranet.Web.Setup;

public sealed record ConfigureDatabaseRequest(string Provider, string ConnectionString);

public sealed record CreateFirstAdminRequest(string UserName, string Password, string? Email, AuthenticationRequest? Authentication)
{
    public UserEntity CreateUser(PasswordSignInService passwords, bool administrator = true)
    {
        var name = UserName?.Trim();
        var email = Email?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 120 || name.Any(char.IsControl))
            throw new ValidationException("Enter a username of up to 120 characters.");
        if (string.IsNullOrWhiteSpace(Password) || Password.Length is < 12 or > 1024)
            throw new ValidationException("Use a password between 12 and 1,024 characters.");
        if (!string.IsNullOrEmpty(email) && (email.Length > 254 || !new EmailAddressAttribute().IsValid(email)))
            throw new ValidationException("Enter a valid email address or leave it blank.");

        var admin = new UserEntity
        {
            Id = Guid.NewGuid(), UserName = name, NormalizedUserName = name.ToUpperInvariant(),
            Email = string.IsNullOrEmpty(email) ? null : email, Roles = administrator ? ["GlobalAdmin"] : [],
            CreatedUtc = DateTimeOffset.UtcNow, IsActive = true
        };
        admin.PasswordHash = passwords.HashPassword(admin, Password);
        return admin;
    }
}

public sealed class AuthenticationRequest
{
    public string Type { get; init; } = "Local";
    public string? Scheme { get; init; }
    public string? DisplayName { get; init; }
    public string? TenantId { get; init; }
    public string? AuthorizationEndpoint { get; init; }
    public string? TokenEndpoint { get; init; }
    public string? UserInfoEndpoint { get; init; }
    public string? Scopes { get; init; }
    public string? SubjectClaim { get; init; }
    public string? EmailClaim { get; init; }
    public string? Authority { get; init; }
    public string? ClientId { get; init; }
    public string? ClientSecret { get; init; }
    public bool AutoProvision { get; init; }
    public bool RequireVerifiedEmail { get; init; } = true;
    public string? Host { get; init; }
    public string? UserDnTemplate { get; init; }
    public string? TlsMode { get; init; }
    public int? Port { get; init; }
    public string? ServiceProviderEntityId { get; init; }
    public string? IdentityProviderEntityId { get; init; }
    public string? MetadataLocation { get; init; }
    public bool TrustEmailClaim { get; init; }

    public AuthProviderConfig CreateProvider(SignInProvider[] configuredProviders, AuthProviderConfig? existingProvider = null)
    {
        if (Type == "Configured")
        {
            var existing = configuredProviders.FirstOrDefault(p => p.Id == Scheme)
                ?? throw new ValidationException("The selected sign-in provider is unavailable.");
            return new AuthProviderConfig
            {
                Id = Guid.NewGuid(), Name = existing.Id, DisplayName = existing.Name, Type = Type,
                Enabled = true, IsDefault = true, CreatedUtc = DateTimeOffset.UtcNow
            };
        }
        var label = Type switch
        {
            "Local" => "Basic authentication (local membership)",
            "Microsoft" => "Microsoft",
            "Google" => "Google",
            "Oidc" => "OpenID Connect",
            "OAuth2" => "OAuth 2.0",
            "Ldap" => "LDAP / Active Directory",
            "Saml" => "SAML 2.0",
            _ => throw new ValidationException("Select a supported authentication provider.")
        };
        if (DisplayName?.Length > 100) throw new ValidationException("Use a shorter provider name.");
        var provider = new AuthProviderConfig
        {
            Id = Type == "Local" ? Guid.Parse("00000000-0000-0000-0000-000000000001") : existingProvider?.Id ?? Guid.NewGuid(),
            Type = Type, Name = Type == "Local" ? "local" : $"setup-{Type.ToLowerInvariant()}",
            DisplayName = Type == "Local" || string.IsNullOrWhiteSpace(DisplayName) ? label : DisplayName.Trim(),
            Enabled = true, IsDefault = true, AutoProvision = Type != "Local" && AutoProvision,
            CreatedUtc = DateTimeOffset.UtcNow
        };

        switch (Type)
        {
            case "Microsoft":
            case "Google":
            case "Oidc":
            case "OAuth2":
                var microsoftTenant = string.IsNullOrWhiteSpace(TenantId) ? "common" : TenantId.Trim();
                if (Type == "Microsoft" && !Regex.IsMatch(microsoftTenant, @"\A[a-zA-Z0-9][a-zA-Z0-9.-]{0,252}\z"))
                    throw new ValidationException("Enter a Microsoft tenant ID or tenant domain.");
                provider.Authority = Type switch
                {
                    "Microsoft" => $"https://login.microsoftonline.com/{microsoftTenant}/v2.0",
                    "Google" => "https://accounts.google.com",
                    "OAuth2" => null,
                    _ => HttpsUrl(Authority, "authority")
                };
                if (string.IsNullOrWhiteSpace(ClientId) || ClientId.Length > 512 ||
                    string.IsNullOrWhiteSpace(ClientSecret) && existingProvider?.SecretRef is null || ClientSecret?.Length > 8192)
                    throw new ValidationException("Enter the client ID and client secret from your identity provider.");
                provider.ClientId = ClientId.Trim();
                if (Type == "OAuth2")
                {
                    provider.Managed = true;
                    provider.AuthorizationEndpoint = HttpsUrl(AuthorizationEndpoint, "authorization URL");
                    provider.TokenEndpoint = HttpsUrl(TokenEndpoint, "token URL");
                    provider.UserInfoEndpoint = HttpsUrl(UserInfoEndpoint, "user profile URL");
                    provider.Scopes = string.IsNullOrWhiteSpace(Scopes) ? "profile email" : Scopes.Trim();
                    provider.SubjectClaim = string.IsNullOrWhiteSpace(SubjectClaim) ? "id" : SubjectClaim.Trim();
                    provider.EmailClaim = string.IsNullOrWhiteSpace(EmailClaim) ? "email" : EmailClaim.Trim();
                }
                provider.SecretRef = $"admin/setup/{provider.Id:N}/client-secret";
                provider.CallbackPath = Type == "OAuth2" ? SetupAuthentication.Callback(Type) : SetupAuthentication.OidcCallback;
                provider.RequireVerifiedEmail = Type == "Google" || (Type is "Oidc" or "OAuth2" && RequireVerifiedEmail);
                break;
            case "Ldap":
                if (Uri.CheckHostName(Host?.Trim()) == UriHostNameType.Unknown)
                    throw new ValidationException("Enter a directory host name without a URL or port.");
                if (TlsMode is not ("Ldaps" or "StartTls") || Port is null or < 1 or > 65535)
                    throw new ValidationException("Choose LDAPS or StartTLS with a valid port.");
                if (string.IsNullOrWhiteSpace(UserDnTemplate) || UserDnTemplate.Length > 1024 ||
                    !Regex.IsMatch(UserDnTemplate, @"\A[^{}\r\n]*\{0\}[^{}\r\n]*\z"))
                    throw new ValidationException("Include {0} exactly once in the directory username template.");
                provider.Host = Host!.Trim();
                provider.TlsMode = TlsMode;
                provider.Port = Port;
                provider.UserDnTemplate = UserDnTemplate.Trim();
                break;
            case "Saml":
                if (string.IsNullOrWhiteSpace(IdentityProviderEntityId) || IdentityProviderEntityId.Length > 2048)
                    throw new ValidationException("Enter the identity provider entity ID.");
                provider.ServiceProviderEntityId = HttpsUrl(ServiceProviderEntityId, "service provider entity ID");
                provider.IdentityProviderEntityId = IdentityProviderEntityId.Trim();
                provider.MetadataLocation = HttpsUrl(MetadataLocation, "metadata URL");
                provider.TrustEmailClaim = TrustEmailClaim;
                break;
        }
        return provider;
    }

    private static string HttpsUrl(string? value, string label)
    {
        if (value?.Length > 2048 || !Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Query.Length != 0 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ValidationException($"Enter a valid HTTPS {label}.");
        return value!.Trim();
    }
}
