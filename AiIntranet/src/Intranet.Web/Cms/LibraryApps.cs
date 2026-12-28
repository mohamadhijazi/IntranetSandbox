using System.ComponentModel.DataAnnotations;
using System.Text;
using Intranet.Application.Abstractions;
using Intranet.Data;
using Intranet.Data.Configuration;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Intranet.Infrastructure.Ai;
using Intranet.Web.Middleware;
using Intranet.Web.Setup;
using Microsoft.Extensions.Options;

namespace Intranet.Web.Cms;

public sealed record AppProposal(string Html, string Summary, string Reference, ResourceProposal[]? Resources = null);
public sealed record ResourceProposal(string Action, string Slug, string? Name, string? Description, ColumnProposal[]? Fields);
public sealed record ColumnProposal(string InternalName, string Type, string? Label, bool IsRequired, string[]? Choices);
public sealed record SaveAppRequest(string Name, string Html, Guid? LibraryId, string? Summary, string? Reference, int? Revision);

public sealed class LibraryApps(SiteScope scope, ICustomAppStore apps, AppAccess access, IPermissionEvaluator permissions,
    ILibraryStore libraries, ILibraryUploadService uploads, IStorageProvider storage, PortalStore store, FilePublisher publisher,
    IOptions<LibraryUploadOptions> defaults)
{
    private const PermissionMask ReadDraft = PermissionMask.ViewPublished | PermissionMask.ViewDraftPreview;

    public async Task<CustomApp> FindAsync(Guid id, CancellationToken ct)
    {
        var app = await apps.GetByIdAsync(id, ct);
        if (app is null || app.SiteId != scope.Site.Id || app.SubsiteId != scope.SubsiteId)
            throw new KeyNotFoundException("Application not found in this workspace.");
        return app;
    }

    private async Task RequireAsync(Guid id, PermissionMask mask, CancellationToken ct)
    {
        if (!await permissions.AuthorizeAsync(scope.Actor, id, mask, ct))
            throw new UnauthorizedAccessException("Insufficient permission for this application.");
    }

    public async Task<LibraryDefinition> TargetAsync(Guid? id, CustomApp? app, CancellationToken ct)
    {
        if (id is not Guid libraryId || app != null && app.LibraryId != id)
            throw new ValidationException("Select the application library in this workspace.");
        var library = await libraries.GetByIdAsync(libraryId, ct);
        if (library == null || library.SiteId != scope.Site.Id || library.SubsiteId != scope.SubsiteId)
            throw new KeyNotFoundException("Library not found in this workspace.");
        if (app != null && !await access.CanReadAsync(app, scope.Actor, true, ct))
            throw new UnauthorizedAccessException("You cannot edit this app.");
        await RequireAsync(scope.Id, ReadDraft | (app == null ? PermissionMask.Create : PermissionMask.Edit), ct);
        await RequireAsync(libraryId, ReadDraft | PermissionMask.Edit | (app == null ? PermissionMask.Create : 0), ct);
        var policy = await store.SettingAsync<LibraryUploadOptions>("library-upload", ct) ?? defaults.Value;
        foreach (var ext in new[] { ".md", ".html" })
            if ((policy.BlockedExtensions ?? []).Contains(ext, StringComparer.OrdinalIgnoreCase) ||
                policy.AllowedExtensions is { Length: > 0 } && !policy.AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                throw new ValidationException($"The library upload policy must allow {ext} files to save an application.");
        if (app == null && library.Fields.Any(f => f.IsRequired && f.Type != FieldType.Computed && string.IsNullOrWhiteSpace(f.DefaultValue)))
            throw new ValidationException("Choose a library without mandatory metadata, or give required fields defaults.");
        if (app != null)
            foreach (var file in app.DraftFiles)
                await RequireAsync(file.ItemId, ReadDraft | PermissionMask.Edit, ct);
        return library;
    }

    public async Task<string> ReadAsync(CustomApp app, bool draft, string fileName, CancellationToken ct)
    {
        if (!await access.CanReadAsync(app, scope.Actor, draft, ct))
            throw new UnauthorizedAccessException("The application is unavailable.");
        string? content;
        if (app.LibraryId is Guid id)
        {
            var library = await libraries.GetByIdAsync(id, ct) ?? throw new KeyNotFoundException();
            var file = (draft ? app.DraftFiles : app.PublishedFiles).Single(f => f.Name == fileName);
            await RequireAsync(file.ItemId, draft ? ReadDraft : PermissionMask.ViewPublished, ct);
            var item = await libraries.GetItemAsync(library, file.ItemId, ct);
            var version = await libraries.GetVersionAsync(library, file.VersionId, ct);
            if (item is null || item.PublishStatus == ListPublishStatus.Archived || version is null ||
                version.LibraryItemId != file.ItemId || version.FileName != fileName || version.SizeBytes > 4_000_000 ||
                !draft && item.CurrentPublishedVersionId != file.VersionId)
                throw new KeyNotFoundException("The application file is unavailable.");
            using var buffer = new MemoryStream();
            await storage.ReadRangeAsync(version.Id, 0, version.SizeBytes, buffer, ct);
            content = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
        }
        else content = draft ? app.DraftHtml : app.PublishedHtml;
        if (content == null || fileName == "index.html" && !GeneratedAppValidator.TryValidate(content, out _))
            throw new ValidationException("This application cannot run in the sandbox.");
        return content;
    }

    public static void Validate(AppProposal proposal)
    {
        if (!GeneratedAppValidator.TryValidate(proposal.Html, out var error)) throw new ValidationException(error);
        if (string.IsNullOrWhiteSpace(proposal.Summary) || proposal.Summary.Length > 8000 ||
            string.IsNullOrWhiteSpace(proposal.Reference) || proposal.Reference.Length > 16000)
            throw new ValidationException("Provide a summary and a reference for the application.");
    }

    public async Task<IResult> SaveAsync(Guid? id, SaveAppRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 160 || request.Name.Any(char.IsControl))
            throw new ValidationException("Enter an application name up to 160 characters.");
        var app = id.HasValue ? await FindAsync(id.Value, ct) : null;
        if (app != null && (app.LibraryId == null || request.Revision != app.Revision || app.Name != request.Name.Trim()))
            return Results.Conflict(new { detail = "Reload this application before editing its latest revision." });
        var proposal = new AppProposal(request.Html, request.Summary ?? request.Name, request.Reference ?? "See the application source in index.html.");
        Validate(proposal);
        LibraryDefinition? library = null;
        if (request.LibraryId.HasValue || app != null)
        {
            if (!await ChatSettings.EnabledAsync(store, ct)) await RequireAsync(scope.Id, PermissionMask.ManageSite, ct);
            library = await TargetAsync(request.LibraryId, app, ct);
        }
        else await RequireAsync(scope.Id, PermissionMask.ManageSite, ct); // Legacy manual API
        app ??= new CustomApp
        {
            Id = Guid.NewGuid(), SiteId = scope.Site.Id, SubsiteId = scope.SubsiteId, Name = request.Name.Trim(),
            Status = "Draft", DraftHtml = request.Html, CreatedByUserId = scope.Actor, LibraryId = library?.Id
        };
        app.Revision++;
        // Library-backed apps keep only the file pointers in the core catalog.
        app.DraftHtml = library == null ? request.Html : "";
        app.UpdatedUtc = DateTimeOffset.UtcNow;
        if (library != null)
        {
            var folder = "app-" + app.Id.ToString("N");
            var header = $"# {app.Name}\n\nRevision {app.Revision} · {app.UpdatedUtc:yyyy-MM-dd HH:mm} UTC\n\n";
            var info = header + proposal.Summary.Trim() + $"\n\n[Open application]({scope.Path}/apps/{app.Id})\n\n" +
                $"[Current site context]({scope.Api}/ai/info.md)\n\nLibrary folder {library.Slug}/{folder}\n";
            var reference = header + proposal.Reference.Trim() + "\n\n" + AssistantContext.Sdk;
            var files = new List<AppFile>();
            foreach (var (name, content) in new[] { ("info.md", info), ("reference.md", reference), ("index.html", request.Html) })
            {
                var previous = app.DraftFiles.SingleOrDefault(f => f.Name == name);
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                var uploaded = await uploads.UploadAsync(library.Id, previous?.ItemId, scope.Actor, name,
                    name == "index.html" ? "text/html" : "text/plain", stream.Length, stream, ct, "/" + folder);
                files.Add(new(name, uploaded.Item.Id, uploaded.Version.Id));
            }
            if (app.Revision == 1) await store.SetFolderAsync(library.Id, folder, true, ct);
            app.DraftFiles = files.ToArray();
        }
        await apps.SaveAsync(app, ct);
        var path = $"{scope.Path}/apps/{app.Id}";
        var result = new { app.Id, app.Name, app.Status, app.Revision, path };
        return id.HasValue ? Results.Ok(result) : Results.Created("/api/v1" + path, result);
    }

    public async Task<IResult> PublishAsync(Guid id, int? revision, string correlationId, CancellationToken ct)
    {
        await RequireAsync(scope.Id, PermissionMask.ManageSite, ct);
        var app = await FindAsync(id, ct);
        if (revision.HasValue && app.Revision != revision) return Results.Conflict(new { detail = "Review the latest revision before publishing." });
        var html = await ReadAsync(app, true, "index.html", ct);
        if (app.LibraryId is Guid libraryId)
        {
            await RequireAsync(libraryId, PermissionMask.ApprovePublish, ct);
            var library = await libraries.GetByIdAsync(libraryId, ct) ?? throw new KeyNotFoundException();
            var pending = new List<(LibraryItem Item, LibraryFileVersion Version)>();
            foreach (var file in app.DraftFiles)
            {
                await RequireAsync(file.ItemId, PermissionMask.ApprovePublish | ReadDraft, ct);
                var item = await libraries.GetItemAsync(library, file.ItemId, ct);
                var version = await libraries.GetVersionAsync(library, file.VersionId, ct);
                if (item == null || item.LatestVersionId != file.VersionId || item.PublishStatus == ListPublishStatus.Archived ||
                    version == null || version.LibraryItemId != item.Id)
                    return Results.Conflict(new { detail = "An application file changed. Save a new revision before publishing." });
                if (item.CurrentPublishedVersionId != file.VersionId) pending.Add((item, version));
            }
            // Publish the entry point last. A retry skips files already published for this revision.
            foreach (var file in pending.OrderBy(p => p.Version.FileName == "index.html"))
                await publisher.PublishAsync(library, file.Item, file.Version, correlationId, ct);
            app.PublishedFiles = app.DraftFiles;
        }
        app.PublishedRevision = app.Revision;
        app.PublishedHtml = app.LibraryId == null ? html : null;
        app.Status = "Published";
        app.UpdatedUtc = DateTimeOffset.UtcNow;
        await apps.SaveAsync(app, ct);
        return Results.Ok(new { app.Id, app.Status, app.UpdatedUtc });
    }
}
