using System.Security.Claims;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Web.Middleware;

public sealed class SiteScope
{
    public PathString FileRoot { get; set; } = "/webdav";
    public SiteCollection Site { get; set; } = null!;
    public List<Subsite> Ancestors { get; } = [];
    public Guid? SubsiteId => Ancestors.LastOrDefault()?.Id;
    public Guid Id => SubsiteId ?? Site.Id;
    public string Title => Ancestors.LastOrDefault()?.Title ?? Site.Title;
    public string Path => "/sites/" + Site.Slug + string.Concat(Ancestors.Select(s => "/subsites/" + s.Slug));
    public string Api => "/api/v1" + Path;
    public Guid Actor { get; set; }
    public ListDefinition? List { get; set; }
    public LibraryDefinition? Library { get; set; }
    public CmsPage? Page { get; set; }
    public Guid? ItemId { get; set; }
    public Guid ResourceId => ItemId ?? List?.Id ?? Library?.Id ?? Page?.Id ?? Id;
    public string ResourcePath => Path + (List is not null ? "/lists/" + List.Slug : Library is not null
        ? "/libraries/" + Library.Slug : Page is not null ? "/pages/" + Page.Slug : "")
        + (ItemId.HasValue ? "/items/" + ItemId : "");
}

// Resolve each URL segment against its parent. The public path never represents a disk directory.
public sealed class SiteSlugResolverMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private const string HtmlSources = "default-src 'none'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
        "base-uri 'none'; form-action 'none'; ";
    // An opaque sandbox origin cannot send the viewer's cookies with same-origin fetch or module imports.
    // Only enable this for installations where library authors are trusted with the viewer's session.
    private readonly string libraryHtmlPolicy = configuration.GetValue<bool>("LibraryHtml:TrustedSameOrigin")
        ? HtmlSources + "img-src 'self' data: blob:; media-src 'self' data: blob:; font-src 'self' data:; connect-src 'self'; frame-ancestors 'none'"
        : "sandbox allow-scripts; " + HtmlSources + "img-src data: blob:; media-src data: blob:; font-src data:; connect-src 'none'; frame-ancestors 'self'";

    public async Task InvokeAsync(HttpContext context, SiteScope scope, ISiteCollectionStore sites, ISubsiteStore subsites,
        IListDefinitionStore lists, ILibraryStore libraries, PortalStore store, IPermissionEvaluator permissions,
        ISecurityGroupStore groups, ICustomAppStore apps)
    {
        var request = context.Request;
        var path = request.Path;
        var ct = context.RequestAborted;
        var api = path.StartsWithSegments("/api/v1/sites", out var rest);
        var dav = !api && scope.FileRoot.HasValue && path.StartsWithSegments(scope.FileRoot.Add("/sites"), out rest);
        var browser = !api && !dav && path.StartsWithSegments("/sites", out rest);
        var tokenSite = context.User.FindFirstValue("site_id");
        if (path.StartsWithSegments("/api") && context.User.Identity?.AuthenticationType == "PersonalAccessToken")
        {
            var claims = context.User.FindFirstValue("scope")?.Split(' ') ?? [];
            if (path.StartsWithSegments("/api/v1/auth/pats") || !claims.Contains("Api:Write") && (!HttpMethods.IsGet(request.Method) || !claims.Contains("Api:Read")) ||
                tokenSite is not null && (!api || !rest.HasValue || rest.Value == "/"))
                throw new UnauthorizedAccessException("The token does not cover this operation.");
        }
        if (!api && !browser && !dav || !rest.HasValue || rest.Value == "/") { await next(context); return; }
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var user))
            throw new UnauthorizedAccessException("Sign in to access this site.");
        scope.Actor = user;
        var parts = rest.Value!.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (api && parts.Count >= 3 && parts[0].Equals("by-slug", StringComparison.OrdinalIgnoreCase)) parts.RemoveAt(0);
        if (parts.Count == 0 || parts.Count > 76) throw new KeyNotFoundException("Invalid site path.");
        var key = parts[0];
        parts.RemoveAt(0);
        scope.Site = (Guid.TryParse(key, out var siteId) ? await sites.GetByIdAsync(siteId, ct) : await sites.GetBySlugAsync(key, ct))
            ?? throw new KeyNotFoundException("Site not found.");
        if (tokenSite is not null && !string.Equals(tokenSite, scope.Site.Id.ToString("D"), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("The token belongs to another site.");
        await Require(scope.Id, PermissionMask.ViewPublished);
        if (parts.Count > 1 && Is(0, "subsites"))
        {
            var children = await subsites.GetBySiteAsync(scope.Site.Id, ct);
            while (parts.Count >= 2 && Is(0, "subsites"))
            {
                var child = children.FirstOrDefault(s => s.ParentSubsiteId == scope.SubsiteId && Matches(s.Id, s.Slug, parts[1]))
                    ?? throw new KeyNotFoundException("Subsite not found at this location.");
                scope.Ancestors.Add(child);
                await Require(child.Id, PermissionMask.ViewPublished);
                parts.RemoveRange(0, 2);
            }
        }
        if (Is(0, "ai") && Is(1, "apps")) parts.RemoveAt(0);
        if (parts.Count >= 2 && Is(0, "lists"))
        {
            scope.List = (await lists.GetBySiteAsync(scope.Site.Id, ct)).FirstOrDefault(l => l.SubsiteId == scope.SubsiteId && Matches(l.Id, l.Slug, parts[1]))
                ?? throw new KeyNotFoundException("List not found at this location.");
            parts[1] = scope.List.Id.ToString("D");
        }
        if (parts.Count >= 2 && Is(0, "libraries"))
        {
            scope.Library = (await libraries.GetBySiteAsync(scope.Site.Id, ct)).FirstOrDefault(l => l.SubsiteId == scope.SubsiteId && Matches(l.Id, l.Slug, parts[1]))
                ?? throw new KeyNotFoundException("Library not found at this location.");
            parts[1] = scope.Library.Id.ToString("D");
        }
        if (parts.Count >= 2 && Is(0, "pages"))
        {
            scope.Page = (await store.PagesAsync(scope.Id, ct)).FirstOrDefault(p => Matches(p.Id, p.Slug, parts[1]))
                ?? throw new KeyNotFoundException("Page not found.");
            if (browser && scope.Page.Visible(false) is null)
                await Require(scope.Page.Id, PermissionMask.ViewDraftPreview);
        }
        if (scope.ResourceId != scope.Id) await Require(scope.ResourceId, PermissionMask.ViewPublished);
        if (!dav && (scope.List is not null || scope.Library is not null) && parts.Count >= 4 && Is(2, "items"))
        {
            if (!Guid.TryParse(parts[3], out var id) || await groups.GetSecurableObjectAsync(id, ct) is not { } item ||
                item.ParentId != scope.ResourceId || item.SiteId != scope.Site.Id)
                throw new KeyNotFoundException("Item not found in this collection.");
            scope.ItemId = id;
            await Require(id, PermissionMask.ViewPublished);
        }
        if (dav)
        {
            if (scope.Library is null && parts.Count > 1) throw new KeyNotFoundException("Library not found.");
            await next(context);
            return;
        }
        if (browser)
        {
            if (scope.Library is not null && parts.Count >= 3 && !Is(2, "items"))
            {
                await ServeLibraryFileAsync(context, scope, store, context.RequestServices.GetRequiredService<IStorageProvider>(),
                    permissions, apps, string.Join('/', parts.Skip(2)), ct);
                return;
            }
            if (Is(0, "apps") && parts.Count == 2 && Guid.TryParse(parts[1], out var appId))
            {
                var app = await apps.GetByIdAsync(appId, ct);
                if (app is null || app.SiteId != scope.Site.Id || app.SubsiteId != scope.SubsiteId) throw new KeyNotFoundException("Application not found.");
                var preview = app.Status != "Published" || request.Query["preview"] == "true";
                if (!await context.RequestServices.GetRequiredService<AppAccess>().CanReadAsync(app, user, preview, ct))
                    throw new UnauthorizedAccessException("This application is unavailable.");
            }
            else if (parts.Count != 0 && !(parts.Count == 2 && scope.ResourceId != scope.Id || parts.Count == 4 && scope.ItemId.HasValue))
                throw new KeyNotFoundException("Content not found.");
        }
        else
        {
            // Nested scopes share one set of typed endpoints. The full path stays in SiteScope for links and auditing.
            var prefix = "/api/v1/sites/" + scope.Site.Id + (scope.SubsiteId is null ? "" : "/subsites/" + scope.Ancestors[^1].Slug);
            request.Path = prefix + (parts.Count == 0 ? "" : "/" + string.Join('/', parts));
        }
        try { await next(context); }
        finally { request.Path = path; }

        bool Is(int index, string name) => index < parts.Count && parts[index].Equals(name, StringComparison.OrdinalIgnoreCase);
        static bool Matches(Guid id, string slug, string segment) => string.Equals(slug, segment, StringComparison.OrdinalIgnoreCase) ||
            Guid.TryParse(segment, out var key) && id == key;
        async Task Require(Guid id, PermissionMask mask)
        {
            if (!await permissions.AuthorizeAsync(user, id, mask, ct))
                throw new UnauthorizedAccessException("You do not have permission to access this content.");
        }
    }

    private async Task ServeLibraryFileAsync(HttpContext context, SiteScope scope, PortalStore store,
        IStorageProvider blobs, IPermissionEvaluator permissions, ICustomAppStore apps, string rawRelativePath, CancellationToken ct)
    {
        var method = context.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }
        var relativePath = string.Join('/', rawRelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString));
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.Contains("..") || relativePath.Contains('\\') || relativePath.Any(char.IsControl))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Older uploads stored CSS and JavaScript as application/octet-stream.
        var assetType = Path.GetExtension(relativePath).ToLowerInvariant() switch
        {
            ".css" => "text/css",
            ".js" or ".mjs" => "text/javascript",
            _ => null
        };
        var preview = string.Equals(context.Request.Query["preview"], "true", StringComparison.OrdinalIgnoreCase);
        var library = scope.Library!;
        bool MatchesPath(LibraryFileVersion v) =>
            string.Equals((v.FolderPath.Trim('/') + "/" + v.FileName).TrimStart('/'), relativePath, StringComparison.OrdinalIgnoreCase);
        var match = (await store.FilesAsync(library, preview, ct)).FirstOrDefault(MatchesPath);
        // Relative script and stylesheet URLs do not inherit the HTML page's query string.
        // Prefer published assets and keep explicit preview=false strictly published.
        if (match is null && !context.Request.Query.ContainsKey("preview") && assetType is not null)
        {
            preview = true;
            match = (await store.FilesAsync(library, preview, ct)).FirstOrDefault(MatchesPath);
        }
        if (match is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var required = preview ? PermissionMask.ViewDraftPreview : PermissionMask.ViewPublished;
        if (!await permissions.AuthorizeAsync(scope.Actor, match.LibraryItemId, required, ct))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (match.FileName.Equals("index.html", StringComparison.OrdinalIgnoreCase) &&
            await AppAccess.OwnerAsync(apps, library.Id, match, ct) is { } app)
        {
            var draft = preview && !app.PublishedFiles.Any(f => f.VersionId == match.Id);
            if (app.SiteId != scope.Site.Id || app.SubsiteId != scope.SubsiteId ||
                !(draft ? app.DraftFiles : app.PublishedFiles).Any(f => f.VersionId == match.Id))
                throw new KeyNotFoundException("This application revision is unavailable.");
            context.Response.Redirect(scope.Path + "/apps/" + app.Id + (draft ? "?preview=true" : ""));
            return;
        }

        var etag = $"\"{match.Id:N}\"";
        var isHtml = string.Equals(match.NormalizedMimeType, "text/html", StringComparison.OrdinalIgnoreCase) ||
            match.FileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
            match.FileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);
        var inlineSafe = isHtml || assetType is not null || match.NormalizedMimeType is "application/pdf" or "image/png" or "image/jpeg" or "image/gif" or "image/webp"
            or "video/mp4" or "video/webm" or "text/plain";
        var safeFileName = Uri.EscapeDataString(match.FileName);
        context.Response.ContentType = isHtml ? "text/html; charset=utf-8" : assetType ?? match.NormalizedMimeType;
        context.Response.Headers.ETag = etag;
        context.Response.Headers.LastModified = match.CreatedUtc.ToString("R");
        context.Response.Headers.CacheControl = "private, no-cache";
        context.Response.Headers.AcceptRanges = "bytes";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Content-Security-Policy"] = isHtml
            ? libraryHtmlPolicy
            : "sandbox; default-src 'none'; img-src 'self' data:; media-src 'self'; style-src 'unsafe-inline'";
        context.Response.Headers["Content-Disposition"] = $"{(inlineSafe ? "inline" : "attachment")}; filename*=UTF-8''{safeFileName}";

        if (context.Request.Headers.IfNoneMatch.Contains(etag))
        {
            context.Response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }
        if (HttpMethods.IsHead(method))
        {
            context.Response.ContentLength = match.SizeBytes;
            return;
        }

        long offset = 0, end = match.SizeBytes - 1;
        if (context.Request.Headers.Range.Count != 0)
        {
            if (!System.Net.Http.Headers.RangeHeaderValue.TryParse(context.Request.Headers.Range, out var range) ||
                !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) || range.Ranges.Count != 1)
            {
                context.Response.ContentLength = 0;
                context.Response.Headers.ContentRange = $"bytes */{match.SizeBytes}";
                context.Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
                return;
            }
            var part = range.Ranges.Single();
            offset = part.From ?? Math.Max(0, match.SizeBytes - part.To!.Value);
            if (part.From.HasValue && part.To.HasValue) end = Math.Min(part.To.Value, end);
            if (offset > end || offset >= match.SizeBytes)
            {
                context.Response.ContentLength = 0;
                context.Response.Headers.ContentRange = $"bytes */{match.SizeBytes}";
                context.Response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
                return;
            }
            context.Response.StatusCode = StatusCodes.Status206PartialContent;
            context.Response.Headers.ContentRange = $"bytes {offset}-{end}/{match.SizeBytes}";
        }
        context.Response.ContentLength = end - offset + 1;
        await blobs.ReadRangeAsync(match.Id, offset, end - offset + 1, context.Response.Body, ct);
    }
}
