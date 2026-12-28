using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public sealed class AppAccess(IPermissionEvaluator permissions, ILibraryStore libraries)
{
    public static async Task<CustomApp?> OwnerAsync(ICustomAppStore apps, Guid libraryId, LibraryFileVersion file, CancellationToken ct)
    {
        if (!file.FolderPath.StartsWith("/app-", StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(file.FolderPath[5..], "N", out var appId)) return null;
        var app = await apps.GetByIdAsync(appId, ct);
        return app?.LibraryId == libraryId && app.DraftFiles.Any(f => f.ItemId == file.LibraryItemId) ? app : null;
    }

    public async Task<bool> CanReadAsync(CustomApp app, Guid actor, bool draft, CancellationToken ct)
    {
        var scope = app.SubsiteId ?? app.SiteId;
        if (!draft && app.Status != "Published") return false;
        if (draft && app.CreatedByUserId != actor && !await permissions.AuthorizeAsync(actor, scope, PermissionMask.ManageSite, ct))
            return false;
        var required = PermissionMask.ViewPublished | (draft ? PermissionMask.ViewDraftPreview : PermissionMask.None);
        if (!await permissions.AuthorizeAsync(actor, scope, required, ct)) return false;
        if (app.LibraryId is not Guid id) return !draft || await permissions.AuthorizeAsync(actor, scope, PermissionMask.ManageSite, ct);

        var library = await libraries.GetByIdAsync(id, ct);
        var entry = (draft ? app.DraftFiles : app.PublishedFiles).SingleOrDefault(f => f.Name == "index.html");
        if (library == null || entry == null || library.SiteId != app.SiteId || library.SubsiteId != app.SubsiteId ||
            !await permissions.AuthorizeAsync(actor, library.Id, required, ct) ||
            !await permissions.AuthorizeAsync(actor, entry.ItemId, required, ct)) return false;
        var item = await libraries.GetItemAsync(library, entry.ItemId, ct);
        return item is not null && item.PublishStatus != ListPublishStatus.Archived &&
            (draft || item.CurrentPublishedVersionId == entry.VersionId);
    }
}
