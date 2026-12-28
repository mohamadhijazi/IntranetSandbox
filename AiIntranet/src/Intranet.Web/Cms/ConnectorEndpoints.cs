using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Infrastructure.Connectors;
using Intranet.Infrastructure.Secrets;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed record ConnectorRequest(string Name, string Slug, string Kind, string BaseUrl,
    string Authentication, string? UserName, string? HeaderName, string? Secret,
    bool Enabled, Guid[]? AllowedGroupIds, ConnectorOperation[]? Operations,
    string? TokenUrl = null, string? ClientId = null, string? Scopes = null);

public sealed record ConnectorInvocation(JsonElement Input);

public static class ConnectorEndpoints
{
    internal static async Task<ConnectorDefinition[]> AvailableAsync(SiteScope scope, IConnectorService connectors,
        ISecurityGroupStore groups, CancellationToken ct)
    {
        var memberships = await groups.GetUserGroupIdsAsync(scope.Actor, ct);
        return (await connectors.ListAsync(scope.Site.Id, ct)).Where(c => c.SubsiteId == scope.SubsiteId && c.Enabled &&
            (c.AllowedGroupIds.Length == 0 || c.AllowedGroupIds.Intersect(memberships).Any())).ToArray();
    }

    public static void MapConnectors(this RouteGroupBuilder site)
    {
        var group = site.MapGroup("/connectors");
        group.MapGet("", async (SiteScope scope, IConnectorService connectors,
            ISecurityGroupStore groups, CancellationToken ct) =>
        {
            return Results.Ok((await AvailableAsync(scope, connectors, groups, ct))
                .Select(c => Public(c, scope)).ToArray());
        });
        group.MapGet("/manage", async (SiteScope scope, IConnectorService connectors,
            IPermissionEvaluator permissions, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            return Results.Ok((await connectors.ListAsync(scope.Site.Id, ct))
                .Where(c => c.SubsiteId == scope.SubsiteId).Select(c => Managed(c, scope)).ToArray());
        });
        group.MapPost("", async (ConnectorRequest input, SiteScope scope, IConnectorService connectors,
            ISecretProvider secrets, ISecurityGroupStore groups, IPermissionEvaluator permissions,
            IAuditService audit, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            var created = await SaveAsync(null, input, scope, connectors, secrets, groups, audit, ct);
            return Results.Created(scope.Api + "/connectors/" + created.Id, Managed(created, scope));
        });
        group.MapPut("/{id:guid}", async (Guid id, ConnectorRequest input, SiteScope scope, IConnectorService connectors,
            ISecretProvider secrets, ISecurityGroupStore groups, IPermissionEvaluator permissions,
            IAuditService audit, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            var existing = await connectors.GetAsync(id, ct);
            if (existing is null || existing.SiteId != scope.Site.Id || existing.SubsiteId != scope.SubsiteId)
                return Results.NotFound();
            return Results.Ok(Managed(await SaveAsync(existing, input, scope, connectors, secrets, groups, audit, ct), scope));
        });
        group.MapPost("/{id:guid}/operations/{operation}/invoke", async (Guid id, string operation,
            ConnectorInvocation invocation, SiteScope scope, IConnectorService connectors, CancellationToken ct) =>
            Results.Ok(await connectors.ExecuteAsync(id, operation, invocation.Input, scope.Site.Id,
                scope.SubsiteId, scope.Actor, ct)));
    }

    private static object Public(ConnectorDefinition c, SiteScope scope) => new
    {
        c.Id, c.Name, c.Slug, c.Kind,
        operations = c.Operations.Select(o => new { o.Name, o.Method,
            requestFields = o.RequestFields ?? [], queryFields = o.QueryFields ?? [] }).ToArray(),
        apiUrl = scope.Api + "/connectors/" + c.Id
    };

    private static object Managed(ConnectorDefinition c, SiteScope scope) => new
    {
        c.Id, c.Name, c.Slug, c.Kind, c.BaseUrl, c.Authentication, c.UserName, c.HeaderName,
        c.TokenUrl, c.ClientId, c.Scopes,
        c.Enabled, c.AllowedGroupIds, c.Operations, hasSecret = c.SecretRef is not null,
        apiUrl = scope.Api + "/connectors/" + c.Id
    };

    private static async Task<ConnectorDefinition> SaveAsync(ConnectorDefinition? old, ConnectorRequest input,
        SiteScope scope, IConnectorService connectors, ISecretProvider secrets, ISecurityGroupStore groups, IAuditService audit,
        CancellationToken ct)
    {
        var id = old?.Id ?? Guid.NewGuid();
        var incoming = input.Secret;
        if (incoming is { Length: > 8192 } || incoming?.Any(char.IsControl) == true)
            throw new ValidationException("Credential is invalid or too long.");
        var accountChanged = old is not null && (old.BaseUrl != input.BaseUrl?.Trim() ||
            old.Authentication != input.Authentication || old.UserName != input.UserName?.Trim() ||
            old.HeaderName != input.HeaderName?.Trim() || old.TokenUrl != input.TokenUrl?.Trim() ||
            old.ClientId != input.ClientId?.Trim() || old.Scopes != input.Scopes?.Trim());
        var reference = input.Authentication == "None" ? null :
            !string.IsNullOrWhiteSpace(incoming) ? "admin/connectors/" + id.ToString("N") + "/" + Guid.NewGuid().ToString("N") :
            accountChanged ? null : old?.SecretRef;
        var item = new ConnectorDefinition(id, scope.Site.Id, scope.SubsiteId,
            input.Name?.Trim() ?? "", input.Slug?.Trim() ?? "", input.Kind ?? "", input.BaseUrl?.Trim() ?? "",
            input.Authentication ?? "", input.UserName?.Trim(), input.HeaderName?.Trim(), reference,
            input.Enabled, input.AllowedGroupIds ?? [], input.Operations ?? [], old?.CreatedUtc ?? DateTimeOffset.UtcNow,
            input.TokenUrl?.Trim(), input.ClientId?.Trim(), input.Scopes?.Trim());
        ConnectorService.Validate(item);
        if ((await connectors.ListAsync(scope.Site.Id, ct)).Any(c => c.Id != id && c.SubsiteId == scope.SubsiteId &&
            string.Equals(c.Slug, item.Slug, StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException("A connector with this key already exists at this site.");
        foreach (var groupId in item.AllowedGroupIds)
        {
            var group = await groups.GetGroupByIdAsync(groupId, ct);
            if (group is null || group.SiteId != scope.Site.Id)
                throw new ValidationException("Connector group must belong to this site.");
        }
        var wroteSecret = reference is not null && !string.IsNullOrWhiteSpace(incoming);
        try
        {
            if (wroteSecret)
            {
                try { await secrets.SetSecretAsync(reference!, incoming!, ct); }
                catch (SecretProviderException)
                {
                    throw new ValidationException("Configure the 32-byte SECRETS_MASTER_KEY to use the database vault.");
                }
            }
            await connectors.SaveAsync(item, ct);
        }
        catch
        {
            if (wroteSecret) await secrets.DeleteSecretAsync(reference!, CancellationToken.None);
            throw;
        }
        if (old?.SecretRef is { } previous && previous != reference)
            await secrets.DeleteSecretAsync(previous, ct);
        await audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = scope.Actor.ToString("D"), ActorType = "User",
            Action = old is null ? "ConnectorCreated" : "ConnectorUpdated", TargetType = "Connector",
            TargetId = id.ToString("D"), SiteId = scope.Site.Id, Scope = "Connector",
            CorrelationId = Guid.NewGuid().ToString("N"), Outcome = "Succeeded",
            SanitizedDetailsJson = JsonSerializer.Serialize(new { item.Enabled, item.Kind, item.Authentication }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
        return item;
    }
}
