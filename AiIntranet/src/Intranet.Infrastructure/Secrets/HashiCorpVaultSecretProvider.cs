using System.Net.Http.Json;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace Intranet.Infrastructure.Secrets;

public sealed class HashiCorpVaultSecretProvider(
    HttpClient httpClient,
    IOptions<VaultOptions> options,
    ISecretAuditSink auditSink) : ISecretProvider
{
    private readonly VaultOptions _options = options.Value;

    public async Task<string> GetSecretAsync(string secretRef, CancellationToken ct)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, DataPath(secretRef), ct);
        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new SecretProviderException();
        }

        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var value = document.RootElement.GetProperty("data").GetProperty("data").GetProperty("value").GetString();
            if (string.IsNullOrEmpty(value))
            {
                throw new SecretProviderException();
            }

            await auditSink.RecordSecretEventAsync("SecretRead", secretRef, ct);
            return value;
        }
        catch (SecretProviderException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new SecretProviderException();
        }
    }

    public async Task SetSecretAsync(string secretRef, string secret, CancellationToken ct)
    {
        using var request = await CreateRequestAsync(HttpMethod.Post, DataPath(secretRef), ct);
        request.Content = JsonContent.Create(new { data = new { value = secret } });
        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new SecretProviderException();
        }

        await auditSink.RecordSecretEventAsync("SecretWritten", secretRef, ct);
    }

    public async Task DeleteSecretAsync(string secretRef, CancellationToken ct)
    {
        using var request = await CreateRequestAsync(HttpMethod.Delete, MetadataPath(secretRef), ct);
        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new SecretProviderException();
        }

        await auditSink.RecordSecretEventAsync("SecretDeleted", secretRef, ct);
    }

    public async Task<string> GetMaskedPreviewAsync(string secretRef, CancellationToken ct)
    {
        var secret = await GetSecretAsync(secretRef, ct);
        return Mask(secret);
    }

    private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.Address))
        {
            throw new SecretProviderException();
        }

        var request = new HttpRequestMessage(method, new Uri(new Uri(_options.Address.TrimEnd('/') + "/"), path));
        var token = string.IsNullOrWhiteSpace(_options.Token)
            ? await LoginWithAppRoleAsync(ct)
            : _options.Token;
        request.Headers.Add("X-Vault-Token", token);
        return request;
    }

    private async Task<string> LoginWithAppRoleAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.RoleId) || string.IsNullOrWhiteSpace(_options.SecretId) || string.IsNullOrWhiteSpace(_options.Address))
        {
            throw new SecretProviderException();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(_options.Address.TrimEnd('/') + "/"), "v1/auth/approle/login"))
        {
            Content = JsonContent.Create(new { role_id = _options.RoleId, secret_id = _options.SecretId })
        };
        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new SecretProviderException();
        }

        try
        {
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return document.RootElement.GetProperty("auth").GetProperty("client_token").GetString()
                ?? throw new SecretProviderException();
        }
        catch (SecretProviderException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new SecretProviderException();
        }
    }

    private string DataPath(string secretRef) => $"v1/{Uri.EscapeDataString(_options.Mount)}/data/{EscapeSecretRef(secretRef)}";

    private string MetadataPath(string secretRef) => $"v1/{Uri.EscapeDataString(_options.Mount)}/metadata/{EscapeSecretRef(secretRef)}";

    private static string EscapeSecretRef(string secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef) || secretRef.Split('/').Any(segment => segment is "" or "." or ".."))
        {
            throw new SecretProviderException();
        }

        return string.Join('/', secretRef.Split('/').Select(Uri.EscapeDataString));
    }

    private static string Mask(string value) => value.Length <= 8
        ? "********"
        : $"{value[..3]}…{value[^4..]}";
}
