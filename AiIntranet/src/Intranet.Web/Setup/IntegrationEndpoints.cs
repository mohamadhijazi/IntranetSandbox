using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using System.Security.Claims;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Infrastructure.Ai;
using Intranet.Infrastructure.Mail;
using Intranet.Infrastructure.Malware;
using Intranet.Infrastructure.Secrets;
using Intranet.Security;
using Intranet.Providers;
using Intranet.Domain.Enums;

namespace Intranet.Web.Setup;

public sealed record RegisterDatabase(string Name, string Provider, string ConnectionString);
public sealed record SignInSettings(bool Enabled, AuthenticationRequest Provider);
public sealed record MailSettings(bool Enabled, string Host, int Port, string Security, string FromAddress,
    string FromName, string? UserName, string[] AllowedRecipientDomains, string? Password);
public sealed record ModelSettings(bool Enabled, string BaseUrl, string[] AllowedModels, string? ApiKey);
public sealed record ChatSettings(bool Enabled)
{
    public static async Task<bool> EnabledAsync(PortalStore store, CancellationToken ct) =>
        (await store.SettingAsync<ChatSettings>("embedded-chat", ct))?.Enabled == true;
}
public sealed record UploadPolicySettings(string[] AllowedExtensions, string[] BlockedExtensions, long MaxUploadBytes);
public sealed record MalwareSettings(bool Enabled, bool AllowUploadWhenUnavailable, string Host, int Port, int TimeoutSeconds);

public static class IntegrationEndpoints
{
    private static readonly Dictionary<string,string> Endpoints = new()
    {
        ["bedrock"] = "https://bedrock-runtime.us-east-1.amazonaws.com/",
        ["openai"] = "https://api.openai.com/", ["claude"] = "https://api.anthropic.com/",
        ["gemini"] = "https://generativelanguage.googleapis.com/", ["deepseek"] = "https://api.deepseek.com/",
        ["groq"] = "https://api.groq.com/openai/", ["grok"] = "https://api.x.ai/", ["ollama"] = "http://localhost:11434/"
    };

    public static IEnumerable<string> ModelIds => Endpoints.Keys;

    public static void MapIntegrationSettings(this WebApplication app)
    {
        var admin = app.MapGroup("/api/v1/admin/settings").RequireAuthorization(policy => policy.RequireRole("GlobalAdmin"));
        admin.MapGet("", ReadAsync);
        admin.MapPost("/databases", RegisterAsync);
        admin.MapGet("/hosts", async (IAlternateAccessMappingStore mappings, CancellationToken ct) =>
            Results.Ok((await mappings.GetActiveAsync(ct)).Select(m => new { m.Id, m.HostName, m.Port, m.Zone, m.IsCanonical })));
        admin.MapPost("/members", async (CreateFirstAdminRequest input, PasswordSignInService passwords, PortalStore store, CancellationToken ct) =>
        {
            var member = input.CreateUser(passwords, administrator: false);
            await store.AddMemberAsync(member, ct);
            return Results.Ok(new { member.Id, member.UserName });
        });
        app.MapGet("/api/v1/auth/pats", async (PortalStore store, HttpContext context, CancellationToken ct) =>
        {
            var owner = Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            return Results.Ok((await store.TokensAsync(owner, ct)).Select(t => new { t.Id, t.Prefix, t.Scopes, t.SiteId, t.ExpiresUtc }));
        }).RequireAuthorization();
        app.MapDelete("/api/v1/auth/pats/{id:guid}", async (Guid id, PortalStore store, HttpContext context, CancellationToken ct) =>
        {
            await store.RevokeTokenAsync(id, Guid.Parse(context.User.FindFirstValue(ClaimTypes.NameIdentifier)!), ct);
            return Results.NoContent();
        }).RequireAuthorization();
        admin.MapPut("/login", SaveLoginAsync);
        admin.MapPut("/smtp", SaveSmtpAsync);
        admin.MapPut("/uploads", SaveUploadsAsync);
        admin.MapPut("/ai/{id}", SaveAiAsync);
        admin.MapPut("/chat", async (ChatSettings settings, PortalStore store, CancellationToken ct) =>
        {
            await store.SaveSettingAsync("embedded-chat", settings, ct);
            return Results.NoContent();
        });
        admin.MapPut("/malware", SaveMalwareAsync);
    }

    private static async Task<IResult> RegisterAsync(RegisterDatabase input, IDatabaseConfigurationService configuration,
        DatabaseConnectionFactory connections, IDatabaseMigrationRunner migrations, PortalStore store,
        ISecretProvider secrets, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 100) throw new ValidationException("Enter a database name.");
        try
        {
            var candidate = DatabaseSetup.Prepare(input.Provider, input.ConnectionString, configuration.DataDirectory);
            var id = Guid.NewGuid();
            await WithSecretAsync(secrets, "databases", input.ConnectionString.Trim(), null, false, async reference =>
            {
                await using var connection = await connections.OpenConnectionAsync(candidate.Provider, candidate.ConnectionString, ct);
                await migrations.ApplyAsync(connection, candidate.Provider, ct);
                await store.RegisterDatabaseAsync(new ContentDatabase
                {
                    Id = id, Name = input.Name.Trim(), Provider = candidate.Provider, EncryptedConnectionStringRef = reference!,
                    IsActive = true, IsDefault = false, MaxCapacityBytes = long.MaxValue, CreatedUtc = DateTimeOffset.UtcNow
                }, ct);
            }, ct);
            return Results.Ok(new { id, name = input.Name });
        }
        catch (Exception ex) when (ex is not (ValidationException or OperationCanceledException))
        {
            return Results.BadRequest(new { detail = "Could not register this database. Check its name, connection and schema permissions." });
        }
    }

    private static async Task<IResult> ReadAsync(IAuthProviderStore providers, PortalStore store,
        Microsoft.Extensions.Options.IOptions<MalwareScanOptions> malwareDefaults,
        Microsoft.Extensions.Options.IOptions<Intranet.Data.Configuration.LibraryUploadOptions> uploadDefaults,
        HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var all = await providers.GetProvidersAsync(ct);
        var login = SetupAuthentication.Types.Select(type =>
        {
            var provider = all.FirstOrDefault(p => p.Type == type && (p.IsDefault || p.Managed));
            return new
            {
                type, enabled = provider?.Enabled ?? false, displayName = provider?.DisplayName,
                isDefault = provider?.IsDefault ?? false, clientId = provider?.ClientId, authority = provider?.Authority,
                tenantId = type == "Microsoft" ? provider?.Authority?.Split('/').ElementAtOrDefault(3) ?? "common" : null,
                callbackPath = provider?.CallbackPath ?? SetupAuthentication.Callback(type),
                authorizationEndpoint = provider?.AuthorizationEndpoint, tokenEndpoint = provider?.TokenEndpoint,
                userInfoEndpoint = provider?.UserInfoEndpoint, scopes = provider?.Scopes, subjectClaim = provider?.SubjectClaim,
                emailClaim = provider?.EmailClaim, autoProvision = provider?.AutoProvision ?? true,
                requireVerifiedEmail = provider?.RequireVerifiedEmail ?? true, hasSecret = provider?.SecretRef is not null,
                host = provider?.Host, userDnTemplate = provider?.UserDnTemplate,
                tlsMode = provider?.TlsMode ?? "Ldaps", port = provider?.Port ?? 636,
                serviceProviderEntityId = provider?.ServiceProviderEntityId,
                identityProviderEntityId = provider?.IdentityProviderEntityId,
                metadataLocation = provider?.MetadataLocation, trustEmailClaim = provider?.TrustEmailClaim ?? false
            };
        });
        var smtp = await store.SettingAsync<SmtpOptions>("smtp", ct) ?? new SmtpOptions { Enabled = false };
        var ai = new List<object>();
        foreach (var (id, url) in Endpoints)
        {
            var model = await store.SettingAsync<ProviderSettings>("ai/" + id, ct) ?? new(false, url, [], null);
            ai.Add(new { id, model.Enabled, model.BaseUrl, model.AllowedModels, hasSecret = model.SecretRef is not null });
        }
        var malware = await store.SettingAsync<MalwareScanOptions>("malware-scan", ct) ?? malwareDefaults.Value;
        var uploads = await store.SettingAsync<Intranet.Data.Configuration.LibraryUploadOptions>("library-upload", ct) ?? uploadDefaults.Value;
        return Results.Ok(new
        {
            login, ai, chatEnabled = await ChatSettings.EnabledAsync(store, ct),
            defaultLogin = all.FirstOrDefault(p => p.IsDefault && p.Enabled)?.DisplayName ?? "Local membership",
            smtp = new { smtp.Enabled, smtp.Host, smtp.Port, smtp.Security, smtp.FromAddress, smtp.FromName, smtp.UserName,
                smtp.AllowedRecipientDomains, hasSecret = smtp.PasswordSecretRef is not null },
            malware = new { malware.Enabled, malware.AllowUploadWhenUnavailable, malware.Host, malware.Port, malware.TimeoutSeconds },
            uploads = new { uploads.AllowedExtensions, uploads.BlockedExtensions, uploads.MaxUploadBytes }
        });
    }

    private static async Task<IResult> SaveLoginAsync(SignInSettings request, IAuthProviderStore providers,
        SetupAuthentication setup, ISecretProvider secrets, CancellationToken ct)
    {
        var input = request.Provider;
        if (input is null || !SetupAuthentication.Types.Contains(input.Type)) return Results.BadRequest();
        var all = await providers.GetProvidersAsync(ct);
        var old = all.FirstOrDefault(p => p.Type == input.Type && (p.IsDefault || p.Managed));
        if (!request.Enabled)
        {
            if (old is null) return Results.NoContent();
            old.Enabled = false;
            await providers.UpdateProviderAsync(old, ct);
        }
        else
        {
            var provider = input.CreateProvider([], old);
            var changed = old is not null && (old.Authority != provider.Authority || old.ClientId != provider.ClientId ||
                old.AuthorizationEndpoint != provider.AuthorizationEndpoint || old.TokenEndpoint != provider.TokenEndpoint ||
                old.UserInfoEndpoint != provider.UserInfoEndpoint || old.SubjectClaim != provider.SubjectClaim ||
                old.Host != provider.Host || old.UserDnTemplate != provider.UserDnTemplate ||
                old.TlsMode != provider.TlsMode || old.Port != provider.Port ||
                old.ServiceProviderEntityId != provider.ServiceProviderEntityId ||
                old.IdentityProviderEntityId != provider.IdentityProviderEntityId ||
                old.MetadataLocation != provider.MetadataLocation);
            provider.Managed = old?.Managed ?? true;
            provider.IsDefault = old?.IsDefault ?? false;
            provider.CallbackPath = SetupAuthentication.BrowserTypes.Contains(input.Type)
                ? provider.Managed ? SetupAuthentication.Callback(input.Type) : SetupAuthentication.OidcCallback : null;
            // Do not associate old subjects with accounts from a different issuer.
            provider.Name = old is null || changed ? "login-" + Guid.NewGuid().ToString("N") : old.Name;
            await WithSecretAsync(secrets, "login", input.ClientSecret, old?.SecretRef, changed, async reference =>
            {
                provider.SecretRef = reference;
                if (old is null) await providers.CreateProviderAsync(provider, ct);
                else if (!await providers.UpdateProviderAsync(provider, ct)) throw new InvalidOperationException("Provider changed.");
            }, ct);
        }
        var current = await providers.GetProvidersAsync(ct);
        setup.Apply(current.FirstOrDefault(p => p.IsDefault && p.Enabled));
        setup.ApplyManaged(current);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveMalwareAsync(MalwareSettings request, PortalStore store, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host) || request.Host.Length > 253 ||
            request.Port is < 1 or > 65535 || request.TimeoutSeconds is < 1 or > 300)
            throw new ValidationException("Enter a valid scanner host, port, and timeout.");
        if (Uri.CheckHostName(request.Host) == UriHostNameType.Unknown)
            throw new ValidationException("Enter a valid malware scanner host.");
        await store.SaveSettingAsync("malware-scan", new MalwareScanOptions
        {
            Enabled = request.Enabled,
            AllowUploadWhenUnavailable = request.AllowUploadWhenUnavailable,
            Host = request.Host.Trim(),
            Port = request.Port,
            TimeoutSeconds = request.TimeoutSeconds
        }, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveAiAsync(string id, ModelSettings request, PortalStore store, ISecretProvider secrets, CancellationToken ct)
    {
        if (!Endpoints.ContainsKey(id)) return Results.NotFound();
        var key = "ai/" + id;
        var old = await store.SettingAsync<ProviderSettings>(key, ct);
        var url = request.BaseUrl?.Trim().TrimEnd('/') + "/";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !AiModelGateway.IsAllowedEndpoint(id, uri, true))
            throw new ValidationException("Enter an HTTPS base URL. Local Ollama can also use HTTP.");
        var models = (request.AllowedModels ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()).Distinct().ToArray();
        if (request.Enabled && models.Length == 0 || models.Any(m => m.Length > 128 || m.Any(char.IsControl)))
            throw new ValidationException("Enter the approved model IDs.");
        if (id != "ollama" && request.Enabled && old?.SecretRef is null && string.IsNullOrWhiteSpace(request.ApiKey))
            throw new ValidationException("Enter the provider API key.");
        await WithSecretAsync(secrets, key, id == "ollama" ? null : request.ApiKey, old?.SecretRef, old?.BaseUrl != url,
            reference => store.SaveSettingAsync(key, new ProviderSettings(request.Enabled, url, models, reference), ct), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveUploadsAsync(UploadPolicySettings request, PortalStore store, CancellationToken ct)
    {
        static string[] Normalize(string[]? values) => (values ?? [])
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => { var trimmed = v.Trim().ToLowerInvariant(); return trimmed.StartsWith('.') ? trimmed : "." + trimmed; })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var allowed = Normalize(request.AllowedExtensions);
        var blocked = Normalize(request.BlockedExtensions);
        if (allowed.Concat(blocked).Any(ext => !System.Text.RegularExpressions.Regex.IsMatch(ext, @"^\.[a-z0-9]{1,16}$")))
            throw new ValidationException("Extensions must contain only letters and digits (for example: .pdf, .docx, .png).");
        if (allowed.Intersect(blocked, StringComparer.OrdinalIgnoreCase).Any())
            throw new ValidationException("An extension cannot be in both allowed and blocked lists.");
        if (request.MaxUploadBytes is < 1 or > 10_737_418_240)
            throw new ValidationException("Maximum upload size must be between 1 byte and 10 GB.");

        await store.SaveSettingAsync("library-upload", new Intranet.Data.Configuration.LibraryUploadOptions
        {
            AllowedExtensions = allowed, BlockedExtensions = blocked, MaxUploadBytes = request.MaxUploadBytes
        }, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SaveSmtpAsync(MailSettings request, PortalStore store, ISecretProvider secrets, CancellationToken ct)
    {
        var old = await store.SettingAsync<SmtpOptions>("smtp", ct);
        var domains = (request.AllowedRecipientDomains ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).Distinct().ToArray();
        if (request.Security is not ("StartTls" or "SslOnConnect") || request.Port is < 1 or > 65535 ||
            Uri.CheckHostName(request.Host) != UriHostNameType.Dns || !MailAddress.TryCreate(request.FromAddress, out _) ||
            domains.Length == 0 || domains.Any(d => Uri.CheckHostName(d) != UriHostNameType.Dns))
            throw new ValidationException("Check the SMTP host, TLS setting, port, sender and allowed recipient domains.");
        var user = string.IsNullOrWhiteSpace(request.UserName) ? null : request.UserName.Trim();
        if (user is not null && old?.PasswordSecretRef is null && string.IsNullOrWhiteSpace(request.Password))
            throw new ValidationException("Enter the SMTP password.");
        var settings = new SmtpOptions
        {
            Enabled = request.Enabled, Host = request.Host, Port = request.Port, Security = request.Security,
            FromAddress = request.FromAddress, FromName = request.FromName, UserName = user, AllowedRecipientDomains = domains
        };
        await WithSecretAsync(secrets, "smtp", user is null ? null : request.Password, old?.PasswordSecretRef,
            user is not null && (old?.Host != request.Host || old.Port != request.Port || old.UserName != user), reference =>
            {
                settings.PasswordSecretRef = user is null ? null : reference;
                return store.SaveSettingAsync("smtp", settings, ct);
            }, ct);
        if (user is null && old?.PasswordSecretRef is { } previous) await secrets.DeleteSecretAsync(previous, ct);
        return Results.NoContent();
    }

    private static async Task WithSecretAsync(ISecretProvider secrets, string key, string? secret, string? previous, bool changed,
        Func<string?,Task> persist, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            if (changed && previous is not null) throw new ValidationException("Re-enter the credential when changing the destination or account.");
            await persist(previous);
            return;
        }
        if (secret.Length > 8192 || secret.Any(char.IsControl)) throw new ValidationException("Invalid credential.");
        var reference = $"admin/{key}/{Guid.NewGuid():N}";
        try { await secrets.SetSecretAsync(reference, secret, ct); }
        catch (SecretProviderException) { throw new ValidationException("Configure the 32-byte SECRETS_MASTER_KEY on the server to use the database vault."); }
        try { await persist(reference); }
        catch
        {
            await secrets.DeleteSecretAsync(reference, CancellationToken.None);
            throw;
        }
        if (previous?.StartsWith("admin/", StringComparison.Ordinal) == true)
            await secrets.DeleteSecretAsync(previous, CancellationToken.None);
    }
}
