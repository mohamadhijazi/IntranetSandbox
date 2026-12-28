using System.Text.Json;
using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface IConnectorService
{
    Task<ConnectorDefinition?> GetAsync(Guid id, CancellationToken ct);
    Task<ConnectorDefinition[]> ListAsync(Guid siteId, CancellationToken ct);
    Task SaveAsync(ConnectorDefinition definition, CancellationToken ct);
    Task<JsonElement> ExecuteAsync(Guid id, string operation, JsonElement input, Guid siteId,
        Guid? subsiteId, Guid userId, CancellationToken ct);
}
