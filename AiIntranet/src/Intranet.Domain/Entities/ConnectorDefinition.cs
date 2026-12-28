namespace Intranet.Domain.Entities;

public sealed record ConnectorOperation(string Name, string Method, string Path,
    Dictionary<string, string>? RequestFields = null, Dictionary<string, string>? QueryFields = null,
    Dictionary<string, string>? ResponseFields = null, string? ResponsePath = null);

public sealed record ConnectorDefinition(Guid Id, Guid SiteId, Guid? SubsiteId, string Name, string Slug,
    string Kind, string BaseUrl, string Authentication, string? UserName, string? HeaderName,
    string? SecretRef, bool Enabled, Guid[] AllowedGroupIds, ConnectorOperation[] Operations,
    DateTimeOffset CreatedUtc, string? TokenUrl = null, string? ClientId = null, string? Scopes = null);
