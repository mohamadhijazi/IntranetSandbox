using System.Net.Http.Json;
using System.Text.Json;
using Intranet.Application.Abstractions;

namespace Intranet.Infrastructure.Connectors;

public sealed class OutboundConnectorClient(HttpClient client) : IOutboundConnectorClient
{
    public async Task<JsonDocument> SendJsonAsync(HttpMethod method, Uri target, JsonElement? body, CancellationToken cancellationToken)
    {
        if (method != HttpMethod.Get && method != HttpMethod.Post && method != HttpMethod.Put && method != HttpMethod.Patch)
            throw new InvalidOperationException("Connector HTTP method is not allowed.");
        using var request = new HttpRequestMessage(method, target);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is { } value) request.Content = JsonContent.Create(value);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("The external connector request failed.", null, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }
}
