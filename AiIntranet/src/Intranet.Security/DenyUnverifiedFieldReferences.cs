using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Security;

/// <summary>Fails closed until reference target stores and ACL hydration are available.</summary>
public sealed class DenyUnverifiedFieldReferences : IFieldReferenceValidator
{
    public Task<bool> IsValidReferenceAsync(FieldDefinition definition, JsonElement value, Guid siteId, Guid userId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
