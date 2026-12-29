using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Application.Exceptions;
using Intranet.Data;
using Intranet.Domain.Enums;
using Microsoft.AspNetCore.Http.Features;

namespace Intranet.Web.Cms;

public static class LibraryUploadEndpoints
{
    private const int MaxFiles = 50;
    private const long MaxBytes = 128L * 1024 * 1024;

    public sealed record UploadForm(IFormFile[] Files, string? FolderPath, string? Metadata);
    public sealed record FileResult(int Index, string FileName, int Status, string? Code = null,
        string? Detail = null, Guid? ItemId = null, Guid? VersionId = null, long? SizeBytes = null);
    public sealed record BatchResult(string FolderPath, int Succeeded, int Failed, List<FileResult> Results);

    public static async Task<IResult> CreateAsync(Guid libraryId, HttpContext context, ILibraryUploadService uploads,
        PortalStore store, IPermissionEvaluator permissions, CancellationToken ct)
    {
        if (context.Request.HasFormContentType)
            return await BatchAsync(libraryId, context, uploads, store, permissions, ct);
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Results.Unauthorized();
        var name = Uri.UnescapeDataString(context.Request.Headers["X-File-Name"].ToString());
        var folderPath = Folder(context.Request, null);
        if (await CheckFolderAsync(store, libraryId, folderPath, ct) is { } problem) return problem;
        var uploaded = await uploads.UploadAsync(libraryId, null, userId, name, context.Request.ContentType ?? "application/octet-stream",
            context.Request.ContentLength, context.Request.Body, ct, folderPath: folderPath, metadata: ContentEndpoints.Metadata(context));
        return Results.Accepted(ContentEndpoints.ItemUrl(context, uploaded.Item.Id), new
        {
            ItemId = uploaded.Item.Id, VersionId = uploaded.Version.Id, uploaded.Version.FileName, uploaded.Version.FolderPath,
            uploaded.Version.SizeBytes, uploaded.Version.NormalizedMimeType, uploaded.Version.Sha256, uploaded.Version.Status
        });
    }

    private static string Folder(HttpRequest request, string? path) =>
        "/" + (path ?? Uri.UnescapeDataString(request.Headers["X-Folder-Path"].ToString())).Trim('/');

    private static async Task<IResult?> CheckFolderAsync(PortalStore store, Guid libraryId, string folderPath, CancellationToken ct)
    {
        var rawFolder = folderPath[1..];
        if (rawFolder.Length > 0)
        {
            if (rawFolder.Length > 1024 || rawFolder.Split('/').Any(s => s.Length is 0 or > 255 || s.EndsWith('.') || s.EndsWith(' ') || s.Any(char.IsControl) || s.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0))
                return Results.BadRequest(new { code = "INVALID_FOLDER_PATH" });
            var existing = await store.FoldersAsync(libraryId, ct);
            if (!existing.Contains(rawFolder, StringComparer.OrdinalIgnoreCase))
                return Results.NotFound(new { code = "FOLDER_NOT_FOUND", detail = "Create the folder before uploading into it." });
        }
        return null;
    }

    // Parse only after authorization. ASP.NET Core spools large multipart sections to temporary files.
    public static async Task<IResult> BatchAsync(Guid libraryId, HttpContext context, ILibraryUploadService uploads,
        PortalStore store, IPermissionEvaluator permissions, CancellationToken ct)
    {
        if (!Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
            return Results.Unauthorized();
        if (!await permissions.AuthorizeAsync(actor, libraryId, PermissionMask.Create, ct)) return Results.Forbid();
        var request = context.Request;
        if (!request.HasFormContentType || request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) != true)
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (request.ContentLength > MaxBytes)
            return Results.Json(new { code = "BATCH_TOO_LARGE" }, statusCode: 413);
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxBytes;

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(new FormOptions
            {
                MultipartBodyLengthLimit = MaxBytes, ValueCountLimit = MaxFiles + 2,
                ValueLengthLimit = 1024 * 1024
            }, ct);
        }
        catch (InvalidDataException)
        {
            return Results.BadRequest(new { code = "INVALID_MULTIPART", detail = "Submit up to 50 files in one multipart request." });
        }
        if (form.Files.Count is 0 or > MaxFiles || form.Files.Any(f => !f.Name.Equals("files", StringComparison.OrdinalIgnoreCase)))
            return Results.BadRequest(new { code = "INVALID_FILES", detail = "Provide 1 to 50 files using the files field." });
        var folder = Folder(request, form["folderPath"].FirstOrDefault());
        if (await CheckFolderAsync(store, libraryId, folder, ct) is { } problem) return problem;
        var metadata = form["metadata"].FirstOrDefault() ?? ContentEndpoints.Metadata(context) ?? "{}";
        JsonElement fields;
        try { fields = JsonSerializer.Deserialize<JsonElement>(metadata); }
        catch (JsonException) { return Results.BadRequest(new { code = "INVALID_METADATA" }); }
        var perFile = fields.ValueKind == JsonValueKind.Array;
        if (perFile ? fields.GetArrayLength() != form.Files.Count || fields.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.Object)
                    : fields.ValueKind != JsonValueKind.Object)
            return Results.BadRequest(new { code = "INVALID_METADATA", detail = "Use a JSON object or one object per file in selection order." });

        var results = new List<FileResult>(form.Files.Count);
        for (var i = 0; i < form.Files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = form.Files[i];
            try
            {
                await using var stream = file.OpenReadStream();
                var saved = await uploads.UploadAsync(libraryId, null, actor, file.FileName, file.ContentType,
                    file.Length, stream, ct, folder, perFile ? fields[i].GetRawText() : metadata);
                results.Add(new(i, file.FileName, 201, ItemId: saved.Item.Id, VersionId: saved.Version.Id, SizeBytes: saved.Version.SizeBytes));
            }
            catch (FileUploadRejectedException ex)
            {
                results.Add(new(i, file.FileName, ex.Code == "FILE_SIZE_INVALID" ? 413 : 422, ex.Code, ex.Message));
            }
            catch (QuotaExceededException ex)
            {
                results.Add(new(i, file.FileName, ex.IsFileSizeViolation ? 413 : 422, "QUOTA_EXCEEDED", ex.Message));
            }
            catch (ValidationException ex) { results.Add(new(i, file.FileName, 422, "VALIDATION_FAILED", ex.Message)); }
            catch (UnauthorizedAccessException) { results.Add(new(i, file.FileName, 403, "FORBIDDEN")); }
            catch (InvalidOperationException) { results.Add(new(i, file.FileName, 409, "UPLOAD_CONFLICT")); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                context.RequestServices.GetRequiredService<ILogger<UploadForm>>()
                    .LogError("Upload {Index} failed in {LibraryId} ({ErrorType}), correlation {TraceId}",
                        i, libraryId, ex.GetType().Name, context.TraceIdentifier);
                results.Add(new(i, file.FileName, 500, "UPLOAD_FAILED"));
            }
        }
        var failed = results.Count(result => result.Status >= 400);
        return Results.Json(new BatchResult(folder, results.Count - failed, failed, results),
            statusCode: failed == 0 ? StatusCodes.Status200OK : StatusCodes.Status207MultiStatus);
    }
}
