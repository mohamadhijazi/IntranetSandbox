using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;
using Intranet.Infrastructure.Ai;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public static class AppFrame
{
    public const string Policy = "sandbox allow-scripts; default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
        "img-src data: blob:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    private const string Bridge = """
        <!doctype html>
        <meta charset="utf-8">
        <script>
        (() => {
          let counter = 0;
          const requests = new Map();
          function call(action, args) {
            return new Promise((resolve, reject) => {
              const id = String(++counter);
              requests.set(id, {resolve, reject});
              parent.postMessage({type:"intranet-sdk", id, action, args}, "*");
            });
          }
          addEventListener("message", event => {
            if (event.source !== parent || !requests.has(event.data?.replyTo)) return;
            const message = event.data, request = requests.get(message.replyTo);
            requests.delete(message.replyTo);
            if (message.error) request.reject(new Error("Access denied"));
            else request.resolve(message.result);
          });
          window.IntranetApp = {
          lists: {
            getItems: key => call("lists.read", [key]),
            createItem: (key, value) => call("lists.create", [key, value]),
            updateItem: (key, id, value) => call("lists.update", [key, id, value]),
            publishItem: (key, id) => call("lists.publish", [key, id]),
            deleteItem: (key, id) => call("lists.delete", [key, id])
          },
            libraries: {getItems: key => call("libraries.read", [key])},
            jobs: {
              list: () => call("jobs.list", []),
              create: definition => call("jobs.create", [definition]),
              history: id => call("jobs.history", [id]),
              run: id => call("jobs.run", [id]),
              pause: id => call("jobs.pause", [id]),
              resume: id => call("jobs.resume", [id]),
              cancel: id => call("jobs.cancel", [id]),
              retry: id => call("jobs.retry", [id]),
              remove: id => call("jobs.remove", [id])
            }
          };
        })();
        </script>
        """;

    public static async Task<IResult> RenderAsync(SiteScope scope, Guid appId, ICustomAppStore apps,
        IPermissionEvaluator permissions, HttpContext context, CancellationToken ct)
    {
        var app = await apps.GetByIdAsync(appId, ct);
        if (app is null || app.SiteId != scope.Site.Id || app.SubsiteId != scope.SubsiteId) return Results.NotFound();
        if (app.Status != "Published") await permissions.RequireAsync(scope, PermissionMask.ManageSite | PermissionMask.ViewDraftPreview, ct);
        var markup = app.Status == "Published" ? app.PublishedHtml : app.DraftHtml;
        if (markup is null || !GeneratedAppValidator.TryValidate(markup, out _)) return Results.NotFound();
        context.Response.Headers["Content-Security-Policy"] = Policy;
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Content(Bridge + markup, "text/html; charset=utf-8");
    }
}
