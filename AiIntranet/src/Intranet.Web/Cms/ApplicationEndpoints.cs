using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;
using Intranet.Infrastructure.Ai;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public static class ApplicationEndpoints
{
    public static void MapApplications(this RouteGroupBuilder group)
    {
        group.MapGet("/apps/{appId:guid}/frame", AppFrame.RenderAsync).ExcludeFromDescription();
        group.MapGet("/apps/{appId:guid}", async (Guid appId, bool? preview, LibraryApps apps,
            HttpContext context, CancellationToken ct) =>
        {
            var app = await apps.FindAsync(appId, ct);
            var draft = app.Status != "Published" || preview == true;
            var html = await apps.ReadAsync(app, draft, "index.html", ct);
            context.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new { app.Id, app.Name, html, app.LibraryId,
                revision = draft ? app.Revision : app.PublishedRevision,
                files = draft ? app.DraftFiles : app.PublishedFiles });
        });
        group.MapPost("/apps", (SaveAppRequest request, LibraryApps apps, CancellationToken ct) =>
            apps.SaveAsync(null, request, ct));
        group.MapPut("/apps/{appId:guid}", (Guid appId, SaveAppRequest request, LibraryApps apps, CancellationToken ct) =>
            apps.SaveAsync(appId, request, ct));
        group.MapPost("/apps/{appId:guid}/publish", (Guid appId, int? revision, LibraryApps apps,
            HttpContext context, CancellationToken ct) => apps.PublishAsync(appId, revision, context.TraceIdentifier, ct));
        group.MapGet("/apps/{appId:guid}/mockup", async (SiteScope scope, Guid appId, LibraryApps apps,
            IPermissionEvaluator permissions, CancellationToken ct) =>
        {
            await permissions.RequireAsync(scope, PermissionMask.ManageSite, ct);
            var app = await apps.FindAsync(appId, ct);
            var html = await apps.ReadAsync(app, app.Status != "Published", "index.html", ct);
            app.DraftHtml = html;
            app.PublishedHtml = null;
            return Results.File(OfflineMockupExporter.Create(app), "text/html; charset=utf-8", $"{app.Name}-mockup.html");
        });
    }
}
