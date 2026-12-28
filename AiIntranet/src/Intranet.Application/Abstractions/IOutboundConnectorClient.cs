using System.Text.Json;

namespace Intranet.Application.Abstractions;

public interface IOutboundConnectorClient
{
    Task<JsonDocument> SendJsonAsync(HttpMethod method, Uri target, JsonElement? body, CancellationToken cancellationToken);
}
