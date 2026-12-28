using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed class AssistantContext(SiteScope scope, IListDefinitionStore lists, ILibraryStore libraries,
    IPermissionEvaluator permissions, IConnectorService connectors, ISecurityGroupStore groups)
{
    public const string Sdk = """
        ## Application API
        Use window.IntranetApp only. All methods return promises and run with the visitor's permissions.
        Collection keys are slugs or IDs in this workspace. Handle denied actions and empty arrays.
        - catalog() returns {site,lists,libraries}. site contains {id,slug,title,subsiteId,subsiteSlug,path,apiUrl}; lists and libraries are arrays of {id,slug,title} visible to the current user. Resolve context before any collection operation.
        - lists.getItems(key, {skip:0,take:100}) returns published [{id,fields,display,status}]. Use fields with exact internal keys. Maximum take is 500.
        - lists.createItem(key,fields) and lists.updateItem(key,id,fields) save a draft and return {id,publishStatus}. Send the full set of writable fields. Computed fields are read-only.
        - lists.publishItem(key,id) requires approval rights. lists.deleteItem(key,id) removes a record.
        - libraries.getItems(key,{skip:0,take:100}) returns published [{id,fileName,folderPath,fields,sizeBytes,versionId}].
        - libraries.upload(key,file,fields) accepts a File from an input and metadata. Returns {itemId,versionId,fileName,status} for a draft.
        - connectors.list() returns available connectors. connectors.invoke(slug,operationName,inputObject) returns the mapped JSON result. Never supply credentials.
        - Published apps can call jobs.list(), jobs.create(definition), jobs.history(id), jobs.run(id), jobs.pause(id), jobs.resume(id), jobs.cancel(id), jobs.retry(id) and jobs.remove(id).
        - A job definition needs name, action and a five-field UTC cron string, e.g. "0 9 * * MON-FRI". Use CreateListItem with listId and fields, UpdateListItem with listId, itemId and fields or InvokeConnector with connectorId, connectorOperation and connectorInput. Use GUIDs for IDs. Scheduling requires confirmation and may need administrator approval.
        - Only perform mutations or invoke connectors in response to deliberate user actions. Never schedule automatically on page load.
        """;

    // Generate for the current actor on each request. A shared snapshot would leak private schema
    // and remain stale after a grant is revoked or a list is renamed.
    public async Task<string> InfoAsync(CancellationToken ct)
    {
        var info = new StringBuilder("# ").AppendLine(scope.Title).AppendLine(scope.Path)
            .AppendLine(scope.Site.Description).AppendLine().AppendLine("## Lists and libraries");
        foreach (var list in (await lists.GetBySiteAsync(scope.Site.Id, ct)).Where(l => l.SubsiteId == scope.SubsiteId))
            await Add("list", list.Id, list.Slug, list.Name, list.Description, list.Fields);
        foreach (var library in (await libraries.GetBySiteAsync(scope.Site.Id, ct)).Where(l => l.SubsiteId == scope.SubsiteId))
            await Add("library", library.Id, library.Slug, library.Name, library.Description, library.Fields);

        info.AppendLine().AppendLine("## Enabled connectors");
        foreach (var c in await ConnectorEndpoints.AvailableAsync(scope, connectors, groups, ct))
        {
            var operations = c.Operations.Select(o => new
            {
                o.Name, o.Method, inputs = (o.RequestFields ?? []).Values.Concat((o.QueryFields ?? []).Values).Distinct(),
                outputs = (o.ResponseFields ?? []).Keys
            });
            info.Append("- ").AppendLine(JsonSerializer.Serialize(new { c.Name, c.Id, c.Slug, operations }, JsonSerializerOptions.Web));
        }
        return Redact(info.ToString());

        async Task Add(string kind, Guid id, string slug, string name, string? description, List<FieldDefinition> fields)
        {
            var mask = await permissions.GetMaskAsync(scope.Actor, id, ct);
            if (!mask.HasFlag(PermissionMask.ViewPublished)) return;
            var columns = fields.OrderBy(f => f.DisplayOrder).Select(f => new
            {
                key = f.InternalName, f.Label, type = f.Type.ToString(), required = f.IsRequired,
                choices = f.AllowedChoicesJson == "[]" ? null : f.AllowedChoicesJson, f.MaxLength, f.Min, f.Max
            });
            info.Append("- ").AppendLine(JsonSerializer.Serialize(new
            {
                kind, name, description, slug, id, actions = SiteEndpoints.Actions(mask), columns
            }, JsonSerializerOptions.Web));
        }
    }

    public static string Redact(string value) => Regex.Replace(value,
        @"(?i)\b(api[_-]?key|password|client[_-]?secret|secret|token|connection[_-]?string)\s*[:=]\s*[^\r\n,]+",
        "$1=[REDACTED]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}
