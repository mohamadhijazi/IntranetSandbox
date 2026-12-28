using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace Intranet.Infrastructure.Ai;

/// <summary>Server-side provider gateway. Provider credentials are resolved only from ISecretProvider.</summary>
public sealed class AiModelGateway(IHttpClientFactory clients, IConfiguration configuration, ISecretProvider secrets, Intranet.Data.PortalStore store) : IAiModelGateway
{
    public async Task<string> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken)
    {
        var provider = request.Provider.Trim().ToLowerInvariant();
        if (provider == "anthropic") provider = "claude";
        if (provider == "google") provider = "gemini";
        if (provider == "xai") provider = "grok";
        var section = configuration.GetSection($"AiProviders:{provider}");
        var managed = await store.SettingAsync<ProviderSettings>("ai/" + provider, cancellationToken);
        if (managed is { Enabled: false }) throw new InvalidOperationException("AI provider is disabled.");
        var baseUrl = managed?.BaseUrl ?? section["BaseUrl"];
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) || !IsAllowedEndpoint(provider, baseUri, managed is not null || section.GetValue<bool>("AllowHttp")))
            throw new InvalidOperationException("AI provider endpoint configuration is invalid.");
        var allowedModels = managed?.AllowedModels ?? section.GetSection("AllowedModels").Get<string[]>();
        if (allowedModels is { Length: > 0 } && !allowedModels.Contains(request.Model, StringComparer.Ordinal))
            throw new InvalidOperationException("AI model is not enabled for this provider.");
        var secretRef = managed is null ? section["SecretRef"] : managed.SecretRef;
        var apiKey = string.IsNullOrWhiteSpace(secretRef) ? null : await secrets.GetSecretAsync(secretRef, cancellationToken);
        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(provider, baseUri, request.Model));
        requestMessage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        requestMessage.Content = new StringContent(BuildPayload(provider, request), Encoding.UTF8, "application/json");
        if (provider == "claude")
        {
            if (apiKey is null) throw new InvalidOperationException("AI provider secret is not configured.");
            requestMessage.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            requestMessage.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else if (provider == "gemini")
        {
            if (apiKey is null) throw new InvalidOperationException("AI provider secret is not configured.");
            requestMessage.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        }
        else if (provider != "ollama")
        {
            if (apiKey is null) throw new InvalidOperationException("AI provider secret is not configured.");
            requestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        using var response = await clients.CreateClient("AiProvider").SendAsync(requestMessage, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("AI provider request failed.");
        if (response.Content.Headers.ContentLength is > 4_194_304)
            throw new InvalidOperationException("AI provider response exceeds the allowed size.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 64 }, cancellationToken);
        return ExtractText(provider, document.RootElement);
    }

    public static bool IsAllowedEndpoint(string provider, Uri uri, bool allowHttp) =>
        uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        (uri.Scheme == Uri.UriSchemeHttps || provider == "ollama" && allowHttp &&
            (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || uri.Host == "127.0.0.1" || uri.Host == "::1"));

    private static Uri BuildEndpoint(string provider, Uri baseUri, string model) => provider switch
    {
        "bedrock" => new Uri(baseUri, $"model/{Uri.EscapeDataString(model)}/converse"),
        "claude" => new Uri(baseUri, "v1/messages"),
        "gemini" => new Uri(baseUri, $"v1beta/models/{Uri.EscapeDataString(model)}:generateContent"),
        "ollama" => new Uri(baseUri, "api/chat"),
        _ => new Uri(baseUri, "v1/chat/completions")
    };

    private static string BuildPayload(string provider, AiCompletionRequest request)
    {
        if (provider == "bedrock")
            return JsonSerializer.Serialize(new
            {
                system = request.Messages.Where(m => m.Role == "system").Select(m => new { text = m.Content }),
                messages = request.Messages.Where(m => m.Role != "system").Select(m => new { role = m.Role, content = new[] { new { text = m.Content } } })
            });
        var conversation = request.Messages.Select(m => new { role = m.Role, content = m.Content });
        if (provider == "claude")
            return JsonSerializer.Serialize(new { model = request.Model, max_tokens = 2048,
                messages = request.Messages.Where(message => message.Role != "system").Select(message => new { role = message.Role, content = message.Content }),
                system = string.Join("\n", request.Messages.Where(message => message.Role == "system").Select(message => message.Content)) });
        if (provider == "gemini")
            return JsonSerializer.Serialize(new
            {
                systemInstruction = new { parts = request.Messages.Where(message => message.Role == "system").Select(message => new { text = message.Content }) },
                contents = request.Messages.Where(message => message.Role != "system").Select(message => new { role = message.Role == "assistant" ? "model" : "user", parts = new[] { new { text = message.Content } } })
            });
        if (provider == "ollama")
            return JsonSerializer.Serialize(new { model = request.Model, stream = false, messages = conversation });
        return JsonSerializer.Serialize(new { model = request.Model, messages = conversation });
    }

    private static string ExtractText(string provider, JsonElement root)
    {
        if (provider == "bedrock")
            return string.Concat(root.GetProperty("output").GetProperty("message").GetProperty("content").EnumerateArray()
                .Where(part => part.TryGetProperty("text", out _)).Select(part => part.GetProperty("text").GetString()));
        if (provider == "claude" && root.TryGetProperty("content", out var claudeContent) && claudeContent.GetArrayLength() > 0)
            return claudeContent[0].GetProperty("text").GetString() ?? string.Empty;
        if (provider == "gemini" && root.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
            return candidates[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? string.Empty;
        if (provider == "ollama" && root.TryGetProperty("message", out var ollamaMessage)) return ollamaMessage.GetProperty("content").GetString() ?? string.Empty;
        return root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
    }
}
