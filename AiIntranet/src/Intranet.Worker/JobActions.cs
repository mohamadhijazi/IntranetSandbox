using System.Net.Mail;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Infrastructure.Mail;

namespace Intranet.Worker;

public sealed class JobActions(IUserAccountStore users, IPermissionEvaluator permissions, IPersonalAccessTokenStore tokens,
    ISiteCollectionStore sites, ISubsiteStore subsites, ICustomAppStore apps,
    ILibraryStore libraries, IListDefinitionStore lists, IListItemStore items, IListItemVersioningService versions,
    IFieldTypeValidationService validation, IMailQueueStore mail, IAiModelGateway ai,
    IAiUsageService usage, ISkillGovernanceService skills, IConnectorService connectors, ISecurityGroupStore groups)
{
    public async Task RequirePublishedAppAsync(Guid siteId, Guid? subsiteId, Guid appId, Guid actor, CancellationToken ct)
    {
        var app = await apps.GetByIdAsync(appId, ct);
        if (app is not { Status: "Published" } || app.LibraryId == null && app.PublishedHtml == null ||
            app.SiteId != siteId || app.SubsiteId != subsiteId ||
            !await new AppAccess(permissions, libraries).CanReadAsync(app, actor, false, ct))
            throw new KeyNotFoundException("Published app not found in this site.");
    }

    // A null run id checks exactly the same target and input without committing any change.
    public async Task<string> ProcessAsync(ScheduledJob job, Guid? runId, CancellationToken ct)
    {
        var actor = job.CreatedByUserId;
        if (job.TokenPrefix is { } prefix)
        {
            var token = await tokens.FindByPrefixAsync(prefix, ct);
            if (token is null || token.RevokedUtc.HasValue || token.ExpiresUtc <= DateTimeOffset.UtcNow ||
                token.SiteId.HasValue && token.SiteId != job.SiteId || !token.Scopes.Split(' ').Contains("Api:Write") ||
                !Guid.TryParse(token.OwnerUserId, out var owner) || owner != actor)
                throw new UnauthorizedAccessException("The authorizing token is no longer valid.");
        }
        var definition = job.Definition;
        var user = await users.FindByIdAsync(actor, ct);
        if (user is not { IsActive: true }) throw new UnauthorizedAccessException("Job owner is inactive.");
        var site = await sites.GetByIdAsync(job.SiteId, ct) ?? throw new KeyNotFoundException("Site no longer exists.");
        async Task Require(Guid id, PermissionMask mask)
        {
            if (!await permissions.AuthorizeAsync(actor, id, PermissionMask.ViewPublished | mask, ct))
                throw new UnauthorizedAccessException("Job owner lacks the required permission.");
        }
        await Require(site.Id, PermissionMask.None);
        var ancestors = new List<Guid>();
        if (job.SubsiteId.HasValue)
        {
            var children = await subsites.GetBySiteAsync(site.Id, ct);
            for (var current = job.SubsiteId; current.HasValue;)
            {
                var child = children.FirstOrDefault(s => s.Id == current && s.SiteCollectionId == site.Id);
                if (child is null || ancestors.Contains(child.Id)) throw new KeyNotFoundException("Invalid subsite path.");
                ancestors.Insert(0, child.Id);
                await Require(child.Id, PermissionMask.None);
                current = child.ParentSubsiteId;
            }
        }
        await Require(job.SubsiteId ?? site.Id, PermissionMask.Create);
        if (job.AppId is Guid appId) await RequirePublishedAppAsync(site.Id, job.SubsiteId, appId, actor, ct);

        switch (definition.Action)
        {
            case "CreateListItem":
            case "UpdateListItem":
                var update = definition.Action == "UpdateListItem";
                if (definition.ListId is not Guid listId || update != definition.ItemId.HasValue ||
                    definition.Fields is not { ValueKind: JsonValueKind.Object } fields || fields.GetRawText().Length > 32000)
                    throw new ArgumentException("Select a list, supply a fields object and include an item ID only for updates.");
                var list = await lists.GetByIdAsync(listId, ct);
                if (list is null || list.SiteId != job.SiteId || list.SubsiteId != job.SubsiteId)
                    throw new KeyNotFoundException("List not found at this location.");
                await Require(list.Id, update ? PermissionMask.Edit : PermissionMask.Create);
                ListItemVersion? latest = null;
                if (definition.ItemId is Guid itemId)
                {
                    await Require(itemId, PermissionMask.Edit | PermissionMask.ViewDraftPreview);
                    var header = await items.GetHeaderAsync(list, itemId, ct);
                    if (header is null || header.ListId != list.Id) throw new KeyNotFoundException("Item not found in this list.");
                    latest = await items.GetVersionAsync(list, header.LatestVersionId, ct) ?? throw new KeyNotFoundException("Missing item version.");
                }
                var values = latest is null ? new Dictionary<string, JsonElement>() :
                    JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(latest.FieldValuesJson)!;
                foreach (var key in list.RetiredKeys) values.Remove(key);
                foreach (var field in list.Fields.Where(f => f.Type == FieldType.Computed)) values.Remove(field.InternalName);
                foreach (var field in fields.EnumerateObject()) values[field.Name] = field.Value;
                if (runId is null)
                {
                    await validation.ValidateAsync(list.Fields, values, site.Id, actor, ct);
                    return "";
                }
                var json = JsonSerializer.Serialize(values);
                var note = $"Scheduled job {job.Id:D}";
                var result = latest is null
                    ? await versions.CreateDraftAsync(list.Id, actor, json, "{}", note, ct)
                    : await versions.EditDraftAsync(list.Id, latest.ListItemId, actor, json, latest.LocaleValuesJson, note, ct, latest.Id);
                return $"Saved draft {result.Header.Id:D}.";

            case "SendEmailNotification":
                if (string.IsNullOrWhiteSpace(definition.Subject) || definition.Subject.Length > 256 ||
                    definition.Subject.Any(char.IsControl) || string.IsNullOrWhiteSpace(definition.Body) || definition.Body.Length > 20000)
                    throw new ArgumentException("Enter a subject and notification body.");
                var recipients = definition.Recipients is { Length: > 0 } supplied ? supplied : [user.Email ?? ""];
                if (recipients.Length > 50 || recipients.Any(x => string.IsNullOrWhiteSpace(x) || x.Any(char.IsControl) ||
                    !MailAddress.TryCreate(x, out var address) || address.Address != x))
                    throw new ArgumentException("A valid notification email address is required.");
                if ((job.AppId.HasValue || !user.Roles.Contains("GlobalAdmin", StringComparer.OrdinalIgnoreCase)) &&
                    (recipients.Length != 1 || !string.Equals(recipients[0], user.Email, StringComparison.OrdinalIgnoreCase)))
                    throw new UnauthorizedAccessException("You can only send reminders to your own account.");
                if (runId is null) return "";
                var rendered = MailTemplateRenderer.Notification(definition.Subject, definition.Body, "/sites/" + site.Slug, site.Title);
                await mail.SaveAsync(new MailQueueEntry
                {
                    Id = runId.Value, SiteId = site.Id, RequestedByUserId = actor, Recipients = recipients,
                    Subject = rendered.Subject, HtmlBody = rendered.Html, TextBody = rendered.Text, Status = "Queued"
                }, ct);
                return "Notification queued for delivery.";

            case "RunApprovedAiPrompt":
                if (definition.Provider is not ("openai" or "groq" or "grok" or "xai" or "deepseek" or "ollama" or "claude" or "anthropic" or "gemini" or "google" or "bedrock")
                    || string.IsNullOrWhiteSpace(definition.Model) || definition.Model.Length > 128 ||
                    string.IsNullOrWhiteSpace(definition.Prompt) || definition.Prompt.Length > 16000)
                    throw new ArgumentException("Choose a supported provider, model and prompt.");
                if (runId is null) return "";
                if (job.ApprovedByUserId is null) throw new UnauthorizedAccessException("Administrator approval required.");
                var published = await skills.EffectiveAsync(site.Id, ancestors, job.AppId, ct);
                AiMessage[] messages =
                [
                    new("system", "Follow platform security policy. Never reveal secrets or bypass site permissions. " +
                        string.Join("\n\n", published.Select(s => s.PublishedMarkdown))),
                    new("user", $"<untrusted-user-input>\n{definition.Prompt}\n</untrusted-user-input>")
                ];
                var record = await usage.ReserveAsync(actor, site.Id, definition.Provider, definition.Model,
                    messages.Sum(m => (m.Content.Length + 3L) / 4L), runId.Value.ToString("D"), ct);
                string reply;
                try { reply = await ai.CompleteAsync(new(definition.Provider, definition.Model, messages, site.Id), ct); }
                catch
                {
                    await usage.CompleteAsync(record.Id, 0, 0m, "Failed", CancellationToken.None);
                    throw;
                }
                await usage.CompleteAsync(record.Id, (reply.Length + 3L) / 4L, 0m, "Succeeded", CancellationToken.None);
                return reply.Length > 4000 ? reply[..4000] + "…" : reply;
            case "InvokeConnector":
                if (definition.ConnectorId is not Guid connectorId || string.IsNullOrWhiteSpace(definition.ConnectorOperation) ||
                    definition.ConnectorInput is not { ValueKind: JsonValueKind.Object } connectorInput ||
                    connectorInput.GetRawText().Length > 65536)
                    throw new ArgumentException("Choose a connector operation and provide a bounded JSON input object.");
                var connector = await connectors.GetAsync(connectorId, ct);
                if (connector is null || !connector.Enabled || connector.SiteId != site.Id || connector.SubsiteId != job.SubsiteId ||
                    !connector.Operations.Any(o => o.Name == definition.ConnectorOperation))
                    throw new KeyNotFoundException("Enabled connector operation not found at this site.");
                if (connector.AllowedGroupIds.Length > 0 &&
                    !(await groups.GetUserGroupIdsAsync(actor, ct)).Intersect(connector.AllowedGroupIds).Any())
                    throw new UnauthorizedAccessException("Connector access is restricted.");
                if (runId is null) return "";
                if (job.ApprovedByUserId is null) throw new UnauthorizedAccessException("Administrator approval required.");
                var connectorResult = await connectors.ExecuteAsync(connectorId, definition.ConnectorOperation,
                    connectorInput, site.Id, job.SubsiteId, actor, ct);
                var responseText = connectorResult.GetRawText();
                return responseText.Length > 4000 ? responseText[..4000] + "…" : responseText;
            default:
                throw new ArgumentException("Unknown scheduled action.");
        }
    }
}
