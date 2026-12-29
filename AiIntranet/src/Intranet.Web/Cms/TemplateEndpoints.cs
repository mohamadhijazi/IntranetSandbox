using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Middleware;

namespace Intranet.Web.Cms;

public sealed record SaveTemplateRequest(string? Name, string? Description, bool IncludeContent = false, bool Shared = false);

public static class TemplateEndpoints
{
    private static Guid Actor(ClaimsPrincipal user) => Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        ? id : throw new UnauthorizedAccessException("Sign in to manage templates.");

    private static bool CanUse(TemplateRecord r, ClaimsPrincipal user) =>
        r.OwnerId == null ? user.IsInRole("GlobalAdmin") :
        r.ApprovedBy.HasValue && (r.Shared || r.OwnerId == Actor(user) || user.IsInRole("GlobalAdmin"));

    private static bool CanDownload(TemplateRecord r, ClaimsPrincipal user) => user.IsInRole("GlobalAdmin") ||
        r.OwnerId == Actor(user) || r.Kind == "Site" && CanUse(r, user);

    public static async Task<TemplateArchive?> OpenAsync(string? key, string kind, ClaimsPrincipal user,
        ITemplateRecordStore records, ITemplateService packages, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (StarterTemplates.All.TryGetValue(key, out var starter))
        {
            if (starter.Package.Kind != kind) throw WrongKind();
            return new(starter.Package);
        }
        if (!Guid.TryParse(key, out var id) || await records.GetByIdAsync(id, ct) is not { } record)
            throw new KeyNotFoundException("Template not found.");
        if (!CanUse(record, user)) throw new UnauthorizedAccessException("This template is private or awaiting approval.");
        if (record.Kind != kind) throw WrongKind();
        return await packages.OpenAsync(record, ct);

        static ValidationException WrongKind() => new("Choose a template matching the resource being created.");
    }

    public static void MapTemplateGallery(this WebApplication app)
    {
        var gallery = app.MapGroup("/api/v1/templates").RequireAuthorization();
        gallery.MapGet("", async (ClaimsPrincipal user, HttpContext http, ITemplateRecordStore records, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            var admin = user.IsInRole("GlobalAdmin");
            var actor = Actor(user);
            var saved = (await records.ListAsync(ct)).Where(r => admin || r.OwnerId == actor || CanUse(r, user))
                .Select(r => new
                {
                    r.Id, r.Name, r.Description, r.Kind, r.Summary, r.Preview, r.IncludeContent, r.CreatedUtc, r.Shared,
                    mine = r.OwnerId == actor, approved = r.ApprovedBy != null || r.OwnerId == null,
                    canApprove = admin && r.ApprovedBy == null && r.OwnerId != null,
                    canDownload = CanDownload(r, user), canUse = CanUse(r, user)
                });
            var starters = StarterTemplates.All.Values.Select(t => new
            {
                t.Id, t.Name, t.Description, t.Package.Kind, summary = t.Package.Summary(), preview = t.Package.Preview(), starter = true,
                approved = true, canDownload = true, canUse = true
            });
            return Results.Ok(saved.Cast<object>().Concat(starters));
        });
        gallery.MapGet("/{key}/download", async (string key, ClaimsPrincipal user, ITemplateRecordStore records,
            ITemplateService packages, CancellationToken ct) =>
        {
            if (StarterTemplates.All.TryGetValue(key, out var starter))
                return Results.Stream(await packages.PackAsync(Guid.NewGuid(), starter.Package, ct), "application/zip", key + ".zip");
            if (!Guid.TryParse(key, out var id) || await records.GetByIdAsync(id, ct) is not { } record)
                return Results.NotFound();
            if (!CanDownload(record, user)) return Results.Forbid();
            return Results.Stream(await packages.ReadArchiveAsync(id, ct), "application/zip", $"{id:D}.zip");
        });
        gallery.MapPost("/{id:guid}/approve", async (Guid id, ClaimsPrincipal user, ITemplateRecordStore records,
            ITemplateService packages, IAuditService audit, HttpContext http, CancellationToken ct) =>
        {
            var record = await records.GetByIdAsync(id, ct);
            if (record == null) return Results.NotFound();
            if (record.ApprovedBy.HasValue || record.OwnerId == null) return Results.Conflict();
            using var archive = await packages.OpenAsync(record, ct);
            await records.ApproveAsync(record, Actor(user), ct);
            await LogAsync(audit, http, record, "TemplateApproved", ct);
            return Results.NoContent();
        }).RequireAuthorization(policy => policy.RequireRole("GlobalAdmin"));
    }

    public static void MapTemplateCapture(this RouteGroupBuilder group)
    {
        group.MapPost("/templates", SaveAsync);
        group.MapPost("/lists/{listId}/templates", SaveAsync);
        group.MapPost("/libraries/{libraryId}/templates", SaveAsync);
    }

    private static async Task<IResult> SaveAsync(SaveTemplateRequest request, SiteScope scope, HttpContext http,
        TemplateCapture capture, ITemplateService packages, IPermissionEvaluator permissions, IAuditService audit, CancellationToken ct)
    {
        if (request.Description?.Length > 2000) throw new ValidationException("Use up to 2,000 characters for the description.");
        var name = SiteEndpoints.Title(request.Name ?? scope.List?.Name ?? scope.Library?.Name ?? scope.Title);
        var package = await capture.CaptureAsync(scope, request.IncludeContent, ct);
        var approved = http.User.IsInRole("GlobalAdmin") || !request.Shared &&
            await permissions.AuthorizeAsync(scope.Actor, scope.ResourceId, PermissionMask.ApprovePublish, ct);
        var record = new TemplateRecord
        {
            Id = Guid.NewGuid(), SourceSiteId = scope.Site.Id, OwnerId = scope.Actor, Name = name,
            Kind = package.Kind, Description = request.Description?.Trim(), Shared = request.Shared,
            IncludeContent = request.IncludeContent, Summary = package.Summary(), Preview = package.Preview(),
            ApprovedBy = approved ? scope.Actor : null, CreatedUtc = DateTimeOffset.UtcNow, Length = 0, Sha256 = ""
        };
        await packages.SaveAsync(record, package, ct);
        await LogAsync(audit, http, record, "TemplateSaved", ct);
        return Results.Created($"/api/v1/templates/{record.Id}/download", new
        {
            record.Id, record.Name, record.Length, record.Sha256, record.Summary, record.Shared, approved
        });
    }

    private static Task LogAsync(IAuditService audit, HttpContext http, TemplateRecord record, string action, CancellationToken ct) =>
        audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = Actor(http.User).ToString("D"), ActorType = "User", Action = action,
            TargetType = "Template", TargetId = record.Id.ToString("D"), SiteId = record.SourceSiteId,
            Scope = record.Kind, CorrelationId = http.TraceIdentifier, Outcome = "Succeeded",
            SanitizedDetailsJson = System.Text.Json.JsonSerializer.Serialize(new { record.IncludeContent, record.Shared }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
}
