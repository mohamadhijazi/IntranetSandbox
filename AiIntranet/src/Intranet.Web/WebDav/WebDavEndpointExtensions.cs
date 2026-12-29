using System.Security.Claims;
using System.Net;
using System.Xml.Linq;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Data.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Web.Cms;
using Intranet.Web.Middleware;

namespace Intranet.Web.WebDav;

public static class WebDavEndpointExtensions
{
    private static readonly XNamespace Dav = "DAV:";
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    private const string Methods = "OPTIONS, PROPFIND, GET, HEAD, PUT, DELETE, MKCOL, MOVE, COPY, LOCK, UNLOCK, PROPPATCH";

    public static void UseWebDavDiscovery(this IApplicationBuilder files)
    {
        files.Use(async (context, next) =>
        {
            if (!context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (HttpMethods.IsOptions(context.Request.Method))
            {
                context.Response.Headers["DAV"] = "1, 2";
                context.Response.Headers["MS-Author-Via"] = "DAV";
                context.Response.Headers.Allow = Methods;
                context.Response.ContentLength = 0;
                return;
            }
            await next(context);
        });
    }

    public static void RunLibraryFileOperations(this IApplicationBuilder files)
    {
        files.Run(RequestDelegateFactory.Create(HandleAsync, new RequestDelegateFactoryOptions
        {
            ServiceProvider = files.ApplicationServices
        }).RequestDelegate);
    }

    private static async Task<IResult> HandleAsync(HttpContext context, SiteScope scope, PortalStore store,
        SiteCatalog catalog, ISiteCollectionStore sites, ILibraryStore libraries, IPermissionEvaluator permissions,
        ILibraryUploadService uploads, IStorageProvider blobs, IRetentionPolicyService retention,
        IDbConnectionFactory connections, IContentDatabaseRegistry databases, CancellationToken ct)
    {
        var request = context.Request;
        var method = request.Method;
        var user = context.User;
        var actor = scope.Actor;
        var mount = scope.FileRoot.Value!;
        if (method == "PROPFIND" && request.Headers["Depth"].ToString() == "infinity") return Results.StatusCode(403);
        var depth = request.Headers["Depth"].ToString() != "0";
        var url = request.Path.Value!.TrimEnd('/');
        if (scope.Library is not { } library)
        {
            if (method != "PROPFIND") return Results.StatusCode(405);
            var children = new List<string>();
            if (url.Length == 0) children.Add(mount.TrimStart('/'));
            else if (Names.Equals(url, mount)) children.Add("sites");
            else if (Names.Equals(url, mount + "/sites"))
            {
                var tokenSite = user.FindFirstValue("site_id");
                foreach (var site in await sites.GetAllAsync(ct))
                    if ((tokenSite is null || Names.Equals(tokenSite, site.Id.ToString())) &&
                        await permissions.AuthorizeAsync(actor, site.Id, PermissionMask.ViewPublished, ct)) children.Add(site.Slug);
            }
            else if (scope.Site is not null && Names.Equals(url, mount + scope.Path)) children.AddRange(["libraries", "subsites"]);
            else if (scope.Site is not null && (Names.Equals(url, mount + scope.Path + "/libraries") ||
                Names.Equals(url, mount + scope.Path + "/subsites")))
                children.AddRange((await catalog.LinksAsync(scope, url.Split('/')[^1].ToLowerInvariant(), false, ct)).Select(l => l.Slug));
            else return Results.NotFound();
            return MultiStatus([Resource(url), .. children.Where(_ => depth).Select(child => Resource(url + "/" + child))]);
        }

        var root = mount + scope.Path + "/libraries/" + library.Slug;
        if (!Names.Equals(root, url) && !url.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)) return Results.NotFound();
        var path = url[root.Length..].Trim('/');
        if (InvalidPath(path))
            return Results.BadRequest();
        var parent = Parent(path);
        var folders = (await store.FoldersAsync(library.Id, ct)).ToHashSet(Names);
        folders.Add("");
        var latest = await store.FilesAsync(library, true, ct);
        var published = await store.FilesAsync(library, false, ct);
        var visible = new List<LibraryFileVersion>();
        foreach (var version in latest)
        {
            var mask = await permissions.GetMaskAsync(actor, version.LibraryItemId, ct);
            if (!mask.HasFlag(PermissionMask.ViewPublished)) continue;
            var selected = mask.HasFlag(PermissionMask.ViewDraftPreview) ? version : published.FirstOrDefault(p => p.LibraryItemId == version.LibraryItemId);
            if (selected is not null) visible.Add(selected);
        }
        var existing = latest.FirstOrDefault(f => Names.Equals(Full(f), path))
            ?? published.FirstOrDefault(f => Names.Equals(Full(f), path));
        // An occupied name can belong to a restricted item or an unpublished draft.
        // Use the same authorized version for a direct path as for directory discovery.
        var file = visible.FirstOrDefault(f => Names.Equals(Full(f), path));
        if (file is null && existing is not null) return Results.NotFound();
        var occupied = latest.Any(f => Names.Equals(Full(f), path));
        var folder = folders.Contains(path);
        if (request.Headers.IfNoneMatch.Contains("*") && (folder || occupied)) return Results.StatusCode(412);
        if (request.Headers.IfMatch.Count > 0 && (file is null || !request.Headers.IfMatch.Contains("*") &&
            !request.Headers.IfMatch.Contains(Tag(file)))) return Results.StatusCode(412);
        switch (method)
        {
            case "PROPFIND":
                if (file is not null) return MultiStatus([Resource(url, file)]);
                if (!folder) return Results.NotFound();
                var rows = new List<XElement> { Resource(url) };
                if (depth)
                {
                    rows.AddRange(folders.Where(f => f.Length > 0 && Names.Equals(Parent(f), path)).Select(f => Resource(root + "/" + f)));
                    rows.AddRange(visible.Where(f => Names.Equals(f.FolderPath.Trim('/'), path)).Select(f => Resource(root + "/" + Full(f), f)));
                }
                return MultiStatus(rows);
            case "HEAD":
            case "GET":
                if (file is null)
                {
                    if (!folder) return Results.NotFound();
                    if (method == "HEAD")
                    {
                        context.Response.ContentLength = 0;
                        context.Response.Headers.CacheControl = "private, no-store";
                        return Results.Empty;
                    }
                    var links = new List<string>();
                    foreach (var child in folders.Where(f => f.Length > 0 && Names.Equals(Parent(f), path)).OrderBy(f => f))
                        links.Add($"""<li><a href="{WebUtility.HtmlEncode(root + "/" + child)}/">{WebUtility.HtmlEncode(child.Split('/')[^1])}/</a></li>""");
                    foreach (var child in visible.Where(f => Names.Equals(f.FolderPath.Trim('/'), path)).OrderBy(f => f.FileName))
                        links.Add($"""<li><a href="{WebUtility.HtmlEncode(root + "/" + Full(child))}">{WebUtility.HtmlEncode(child.FileName)}</a> ({child.SizeBytes:N0} bytes)</li>""");
                    var title = WebUtility.HtmlEncode(path.Length == 0 ? library.Name : path);
                    var html = "<!doctype html><meta charset=\"utf-8\"><title>" + title + "</title><h1>" + title + "</h1><ul>" +
                        string.Join(string.Empty, links) + "</ul>";
                    context.Response.Headers.CacheControl = "private, no-store";
                    return Results.Text(html, "text/html; charset=utf-8");
                }
                context.Response.ContentType = file.NormalizedMimeType;
                context.Response.ContentLength = file.SizeBytes;
                context.Response.Headers.ETag = Tag(file);
                context.Response.Headers.LastModified = file.CreatedUtc.ToString("R");
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers.ContentDisposition = "attachment";
                context.Response.Headers.AcceptRanges = "bytes";
                if (method == "HEAD") return Results.Empty;
                long offset = 0, end = file.SizeBytes - 1;
                if (request.Headers.Range.Count != 0)
                {
                    if (!System.Net.Http.Headers.RangeHeaderValue.TryParse(request.Headers.Range, out var range) ||
                        !Names.Equals(range.Unit, "bytes") || range.Ranges.Count != 1)
                    {
                        context.Response.ContentLength = 0;
                        context.Response.Headers.ContentRange = $"bytes */{file.SizeBytes}";
                        return Results.StatusCode(416);
                    }
                    var part = range.Ranges.Single();
                    offset = part.From ?? Math.Max(0, file.SizeBytes - part.To!.Value);
                    if (part.From.HasValue && part.To.HasValue) end = Math.Min(part.To.Value, end);
                    if (offset > end)
                    {
                        context.Response.ContentLength = 0;
                        context.Response.Headers.ContentRange = $"bytes */{file.SizeBytes}";
                        return Results.StatusCode(416);
                    }
                    context.Response.StatusCode = 206;
                    context.Response.Headers.ContentRange = $"bytes {offset}-{end}/{file.SizeBytes}";
                    context.Response.ContentLength = end - offset + 1;
                }
                await blobs.ReadRangeAsync(file.Id, offset, end - offset + 1, context.Response.Body, ct);
                return Results.Empty;
            case "MKCOL":
                if (folder || occupied) return Results.StatusCode(405);
                if (!folders.Contains(parent)) return Results.Conflict();
                await permissions.RequireAsync(scope, PermissionMask.Create, ct);
                await store.SetFolderAsync(library.Id, path, true, ct);
                return Results.StatusCode(201);
            case "PUT":
            {
                if (folder || !folders.Contains(parent) || occupied && file is null) return Results.Conflict();
                if (file is not null && (file.Id != existing?.Id || !latest.Any(v => v.Id == file.Id)))
                    return Results.StatusCode(412);
                var contentType = request.ContentType ?? "application/octet-stream";
                var contentLength = request.ContentLength is > 0 ? request.ContentLength : null;
                var transferEncoding = request.Headers.TransferEncoding.ToString();
                var bodyPositionBefore = request.Body.CanSeek ? request.Body.Position : -1;
                context.Response.Headers["X-DAV-Transfer-Encoding"] = string.IsNullOrWhiteSpace(transferEncoding) ? "identity" : transferEncoding;
                context.Response.Headers["X-DAV-Content-Length"] = contentLength?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
                context.Response.Headers["X-DAV-Body-CanSeek"] = request.Body.CanSeek.ToString();
                context.Response.Headers["X-DAV-Body-Position-Before"] = bodyPositionBefore.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await using var body = new MemoryStream();
                if (request.Body.CanSeek) request.Body.Position = 0;
                var chunk = new byte[64 * 1024];
                var readCount = 0;
                while (true)
                {
                    var read = await request.Body.ReadAsync(chunk.AsMemory(), ct);
                    if (read == 0) break;
                    await body.WriteAsync(chunk.AsMemory(0, read), ct);
                    readCount += read;
                }
                body.Position = 0;
                contentLength = body.Length;
                context.Response.Headers["X-DAV-Bytes-Received"] = body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var uploaded = await uploads.UploadAsync(library.Id, file?.LibraryItemId, actor, path.Split('/')[^1],
                    contentType, contentLength, body, ct, "/" + parent);
                context.Response.Headers.ETag = Tag(uploaded.Version);
                return Results.StatusCode(existing is null ? 201 : 204);
            }
            case "MOVE":
            case "COPY":
            {
                if (!TryDestinationPath(request, root, out var targetPath)) return Results.BadRequest();
                var destination = targetPath[(root.Length + 1)..];
                if (destination.Length == 0 || InvalidPath(destination)) return Results.BadRequest();
                if (folder && (path.Length == 0 || destination.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)))
                    return Results.StatusCode(403);
                if (!folders.Contains(Parent(destination))) return Results.Conflict();
                if (folders.Contains(destination) || latest.Concat(published).Any(v => Names.Equals(Full(v), destination)))
                    return Results.StatusCode(412);
                if (method == "COPY" && file is null)
                {
                    if (!folder) return Results.NotFound();
                    await permissions.RequireAsync(scope, PermissionMask.Create, ct);
                    var children = visible.Where(v => Full(v).StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
                    var readable = children.Select(v => v.LibraryItemId).ToHashSet();
                    if (latest.Any(v => Full(v).StartsWith(path + "/", StringComparison.OrdinalIgnoreCase) &&
                        !readable.Contains(v.LibraryItemId))) return Results.StatusCode(403);
                    var affectedFolders = folders.Where(f =>
                        Names.Equals(f, path) || f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (affectedFolders.Length == 0) return Results.NotFound();
                    foreach (var sourceFolder in affectedFolders)
                    {
                        var suffix = sourceFolder.Length == path.Length ? "" : sourceFolder[(path.Length + 1)..];
                        var copiedFolder = suffix.Length == 0 ? destination : destination + "/" + suffix;
                        await store.SetFolderAsync(library.Id, copiedFolder, true, ct);
                    }
                    foreach (var child in children)
                    {
                        var suffix = Full(child)[(path.Length + 1)..];
                        var separator = suffix.LastIndexOf('/');
                        var copiedParent = separator >= 0 ? destination + "/" + suffix[..separator] : destination;
                        await using var copySource = new VersionReadStream(blobs, child);
                        await uploads.UploadAsync(library.Id, null, actor, suffix.Split('/')[^1],
                            "application/octet-stream", child.SizeBytes, copySource, ct,
                            "/" + copiedParent, child.CustomMetadataJson);
                    }
                    return Results.StatusCode(201);
                }
                if (method == "COPY")
                {
                    if (file is null) return Results.NotFound();
                    await permissions.RequireAsync(scope, PermissionMask.Create, ct);
                    if (!await permissions.AuthorizeAsync(actor, file.LibraryItemId, PermissionMask.ViewPublished, ct))
                        return Results.StatusCode(403);
                    await using var copySource = new VersionReadStream(blobs, file);
                    var copyResult = await uploads.UploadAsync(library.Id, null, actor,
                        destination.Split('/')[^1], "application/octet-stream", file.SizeBytes,
                        copySource, ct, "/" + Parent(destination), file.CustomMetadataJson);
                    context.Response.Headers.ETag = Tag(copyResult.Version);
                    return Results.StatusCode(201);
                }
                if (folder)
                {
                    await permissions.RequireAsync(scope, PermissionMask.Edit | PermissionMask.Delete, ct);
                    var moving = latest.Concat(published).Where(v =>
                        Full(v).StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)).DistinctBy(v => v.Id).ToArray();
                    var visibleVersions = visible.Select(v => v.Id).ToHashSet();
                    foreach (var itemId in moving.Select(v => v.LibraryItemId).Distinct())
                    {
                        var item = await libraries.GetItemAsync(library, itemId, ct);
                        if (item is null || !visibleVersions.Contains(item.LatestVersionId) || item.LegalHold ||
                            !await permissions.AuthorizeAsync(actor, itemId, PermissionMask.Edit | PermissionMask.Delete, ct) ||
                            !await retention.CanDeleteAsync(itemId, ct))
                            return Results.StatusCode(403);
                    }
                    var affectedFolders = folders.Where(f =>
                        Names.Equals(f, path) || f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (affectedFolders.Length == 0) return Results.NotFound();
                    foreach (var oldFolder in affectedFolders)
                    {
                        var suffix = oldFolder.Length == path.Length ? "" : oldFolder[(path.Length + 1)..];
                        var newFolder = suffix.Length == 0 ? destination : destination + "/" + suffix;
                        await store.SetFolderAsync(library.Id, oldFolder, false, ct);
                        await store.SetFolderAsync(library.Id, newFolder, true, ct);
                    }
                    foreach (var child in moving)
                    {
                        var suffix = Full(child)[(path.Length + 1)..];
                        var separator = suffix.LastIndexOf('/');
                        var newParent = separator >= 0 ? destination + "/" + suffix[..separator] : destination;
                        await MoveLibraryFileFolderAsync(connections, databases, library, child.Id,
                            "/" + newParent, ct);
                    }
                    return Results.StatusCode(201);
                }
                if (file is null) return Results.NotFound();
                if (method == "MOVE")
                {
                    var item = await libraries.GetItemAsync(library, file.LibraryItemId, ct);
                    if (item is null || item.LatestVersionId != file.Id) return Results.StatusCode(412);
                    if (item.LegalHold || !await retention.CanDeleteAsync(item.Id, ct) ||
                        !await permissions.AuthorizeAsync(actor, item.Id, PermissionMask.Delete | PermissionMask.Edit, ct))
                        return Results.StatusCode(403);
                }
                await using var source = new VersionReadStream(blobs, file);
                var result = await uploads.UploadAsync(library.Id, method == "MOVE" ? file.LibraryItemId : null, actor,
                    destination.Split('/')[^1], "application/octet-stream", file.SizeBytes, source, ct, "/" + Parent(destination), file.CustomMetadataJson);
                context.Response.Headers.ETag = Tag(result.Version);
                return Results.StatusCode(201);
            }
            case "DELETE":
                if (file is not null)
                    return await ContentEndpoints.DeleteFileAsync(library.Id, file.LibraryItemId, context, libraries, permissions, retention, ct);
                if (!folder) return Results.NotFound();
                if (path.Length == 0) return Results.StatusCode(403);
                await permissions.RequireAsync(scope, PermissionMask.Delete, ct);
                if (folders.Any(f => f.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) ||
                    latest.Concat(published).Any(v => Full(v).StartsWith(path + "/", StringComparison.OrdinalIgnoreCase))) return Results.Conflict();
                await store.SetFolderAsync(library.Id, path, false, ct);
                return Results.NoContent();
            case "LOCK":
                if (file is null)
                {
                    if (folder || path.Length == 0 || !folders.Contains(parent)) return Results.StatusCode(409);
                    await permissions.RequireAsync(scope, PermissionMask.Create, ct);
                    await using var placeholderBody = new MemoryStream();
                    var placeholder = await uploads.UploadAsync(library.Id, null, actor, path.Split('/')[^1],
                        "application/octet-stream", 0, placeholderBody, ct, "/" + parent);
                    var lockFile = await libraries.GetVersionAsync(library, placeholder.Version.Id, ct);
                    if (lockFile is null) return Results.StatusCode(409);
                    var placeholderToken = await LockAsync(connections, databases, library, lockFile, actor, ct);
                    context.Response.Headers["Lock-Token"] = $"<opaquelocktoken:{placeholderToken}>";
                    context.Response.ContentType = "application/xml; charset=utf-8";
                    return Results.Text(LockDiscoveryXml(root + "/" + path, placeholderToken).ToString(SaveOptions.DisableFormatting),
                        "application/xml; charset=utf-8", statusCode: 200);
                }
                if (!await permissions.AuthorizeAsync(actor, file.LibraryItemId, PermissionMask.Edit, ct))
                    return Results.StatusCode(403);
                var lockToken = await LockAsync(connections, databases, library, file, actor, ct);
                context.Response.Headers["Lock-Token"] = $"<opaquelocktoken:{lockToken}>";
                context.Response.ContentType = "application/xml; charset=utf-8";
                return Results.Text(LockDiscoveryXml(root + "/" + Full(file), lockToken).ToString(SaveOptions.DisableFormatting),
                    "application/xml; charset=utf-8", statusCode: 200);
            case "UNLOCK":
                if (file is null) return Results.StatusCode(409);
                if (!await permissions.AuthorizeAsync(actor, file.LibraryItemId, PermissionMask.Edit, ct))
                    return Results.StatusCode(403);
                var requestedToken = request.Headers["Lock-Token"].ToString().Trim('<', '>');
                if (requestedToken.StartsWith("opaquelocktoken:", StringComparison.OrdinalIgnoreCase))
                    requestedToken = requestedToken["opaquelocktoken:".Length..];
                await UnlockAsync(connections, databases, library, file, actor, requestedToken, ct);
                return Results.NoContent();
            case "PROPPATCH":
                if (file is not null) return MultiStatus([Resource(url, file)]);
                if (folder) return MultiStatus([Resource(url)]);
                return Results.NotFound();
            default: return Results.StatusCode(405);
        }
    }

    private static bool TryDestinationPath(HttpRequest request, string root, out string targetPath)
    {
        targetPath = string.Empty;
        var header = request.Headers["Destination"].ToString();
        if (string.IsNullOrWhiteSpace(header)) return false;

        if (Uri.TryCreate(header, UriKind.Absolute, out var target))
        {
            if (target.Scheme is not ("http" or "https") ||
                target.Query.Length != 0 || target.Fragment.Length != 0 || target.UserInfo.Length != 0 ||
                !Names.Equals(target.Host, request.Host.Host))
                return false;

            var requestPort = request.Host.Port ?? (request.IsHttps ? 443 : 80);
            if (target.Port != requestPort) return false;
            targetPath = Uri.UnescapeDataString(target.AbsolutePath);
        }
        else
        {
            if (!header.StartsWith("/", StringComparison.Ordinal)) return false;
            targetPath = Uri.UnescapeDataString(header);
        }

        if (!targetPath.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            return false;
        targetPath = targetPath.TrimEnd('/');
        return !InvalidPath(targetPath[(root.Length + 1)..]);
    }

    private static bool InvalidPath(string path) =>
        path.Length > 1024 || path.Length > 0 && path.Split('/').Any(segment => segment.Length is 0 or > 255 ||
            segment.EndsWith('.') || segment.EndsWith(' ') || segment.Any(char.IsControl) || segment.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0);

    private static string Full(LibraryFileVersion v) => (v.FolderPath.Trim('/') + "/" + v.FileName).TrimStart('/');
    private static string Parent(string path) => path.LastIndexOf('/') is var at && at >= 0 ? path[..at] : "";
    private static string Tag(LibraryFileVersion file) => $"\"{file.Id:N}\"";

    private static async Task<string> LockAsync(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
        LibraryDefinition library, LibraryFileVersion file, Guid ownerId, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(library.ContentDatabaseId, ct)
            ?? throw new KeyNotFoundException("Library content database was not found.");
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        var itemId = DbGuid(connections, file.LibraryItemId);
        var owner = DbGuid(connections, ownerId);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM LibraryLocks WHERE LibraryItemId = @ItemId AND ExpiresUtc <= @Now",
            new { ItemId = itemId, Now = DateTimeOffset.UtcNow }, cancellationToken: ct));
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM LibraryLocks WHERE LibraryItemId = @ItemId",
            new { ItemId = itemId }, cancellationToken: ct));
        var token = Guid.NewGuid().ToString("D");
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO LibraryLocks (Id, LibraryItemId, OwnerId, LockToken, ExpiresUtc) VALUES (@Id, @ItemId, @OwnerId, @Token, @ExpiresUtc)",
            new
            {
                Id = DbGuid(connections, Guid.NewGuid()),
                ItemId = itemId,
                OwnerId = owner,
                Token = token,
                ExpiresUtc = DateTimeOffset.UtcNow.AddHours(1)
            }, cancellationToken: ct));
        return token;
    }

    private static async Task UnlockAsync(IDbConnectionFactory connections, IContentDatabaseRegistry databases,
        LibraryDefinition library, LibraryFileVersion file, Guid ownerId, string token, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(library.ContentDatabaseId, ct)
            ?? throw new KeyNotFoundException("Library content database was not found.");
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM LibraryLocks WHERE LibraryItemId = @ItemId AND OwnerId = @OwnerId AND LockToken = @Token",
            new
            {
                ItemId = DbGuid(connections, file.LibraryItemId),
                OwnerId = DbGuid(connections, ownerId),
                Token = token
            }, cancellationToken: ct));
    }

    private static object DbGuid(IDbConnectionFactory connections, Guid value) =>
        connections.CoreProvider is DatabaseProvider.Sqlite or DatabaseProvider.MySql
            ? value.ToString("D")
            : value;

    private static async Task MoveLibraryFileFolderAsync(IDbConnectionFactory connections,
        IContentDatabaseRegistry databases, LibraryDefinition library, Guid versionId,
        string folderPath, CancellationToken ct)
    {
        var database = await databases.GetByIdAsync(library.ContentDatabaseId, ct)
            ?? throw new KeyNotFoundException("Library content database was not found.");
        await using var connection = await connections.CreateContentConnectionAsync(database, ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE LibraryFileVersions SET FolderPath = @FolderPath WHERE Id = @Id",
            new { FolderPath = folderPath, Id = DbGuid(connections, versionId) },
            cancellationToken: ct));
    }

    private static XElement LockDiscoveryXml(string href, string token)
    {
        return new XElement(Dav + "prop",
            new XElement(Dav + "lockdiscovery",
                new XElement(Dav + "activelock",
                    new XElement(Dav + "lockscope", new XElement(Dav + "exclusive")),
                    new XElement(Dav + "locktype", new XElement(Dav + "write")),
                    new XElement(Dav + "locktoken", new XElement(Dav + "href", "opaquelocktoken:" + token)),
                    new XElement(Dav + "depth", "0"),
                    new XElement(Dav + "timeout", "Second-3600"))));
    }
    private static IResult MultiStatus(IEnumerable<XElement> rows) => Results.Text(
        new XElement(Dav + "multistatus", new XAttribute(XNamespace.Xmlns + "d", Dav.NamespaceName), rows)
            .ToString(SaveOptions.DisableFormatting), "application/xml; charset=utf-8", statusCode: 207);

    private static XElement Resource(string path, LibraryFileVersion? file = null)
    {
        var href = string.Join("/", path.Split('/').Select(Uri.EscapeDataString)) + (file is null ? "/" : "");
        // Windows WebClient can reject the entire collection when creationdate has seven fractional digits.
        var created = (file?.CreatedUtc ?? DateTimeOffset.UtcNow).UtcDateTime;
        var properties = new XElement(Dav + "prop",
            new XElement(Dav + "displayname", path.Split('/')[^1]),
            new XElement(Dav + "resourcetype", file is null ? new XElement(Dav + "collection") : null),
            new XElement(Dav + "iscollection", file is null ? "1" : "0"),
            new XElement(Dav + "getlastmodified", created.ToString("R")),
            new XElement(Dav + "creationdate", created.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)),
            new XElement(Dav + "getcontentlength", file?.SizeBytes ?? 0),
            new XElement(Dav + "getcontenttype", file?.NormalizedMimeType ?? "httpd/unix-directory"),
            new XElement(Dav + "supportedlock",
                new XElement(Dav + "lockentry",
                    new XElement(Dav + "lockscope", new XElement(Dav + "exclusive")),
                    new XElement(Dav + "locktype", new XElement(Dav + "write")))),
            new XElement(Dav + "lockdiscovery"));
        if (file is not null)
            properties.Add(new XElement(Dav + "getetag", Tag(file)));
        return new XElement(Dav + "response", new XElement(Dav + "href", href),
            new XElement(Dav + "propstat", properties, new XElement(Dav + "status", "HTTP/1.1 200 OK")));
    }
}
