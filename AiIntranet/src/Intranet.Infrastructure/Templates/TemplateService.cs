using System.IO.Compression;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Infrastructure.Templates;

public sealed class TemplateService(IDataProtectionProvider protection, ITemplateRecordStore records, IStorageProvider blobs) : ITemplateService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector _signer = protection.CreateProtector("Intranet.Templates.v2");
    private const long MaxPackage = 256L * 1024 * 1024;

    public async Task SaveAsync(TemplateRecord record, TemplatePackage package, CancellationToken ct)
    {
        await using var archive = await PackAsync(record.Id, package, ct);
        record.Length = archive.Length;
        record.Sha256 = Convert.ToHexString(await SHA256.HashDataAsync(archive, ct)).ToLowerInvariant();
        archive.Position = 0;
        await blobs.WriteStreamAsync(record.Id, archive, ct);
        // Publish the catalog entry only once the complete package is available.
        await records.SaveAsync(record, ct);
    }

    public async Task<Stream> PackAsync(Guid id, TemplatePackage package, CancellationToken ct)
    {
        var files = Files(package).ToArray();
        if (files.Sum(f => f.Length) > MaxPackage) throw TooLarge();
        var snapshot = JsonSerializer.Serialize(package, JsonOptions);
        if (Encoding.UTF8.GetByteCount(snapshot) + files.Sum(f => f.Length) > MaxPackage) throw TooLarge();
        var manifest = JsonSerializer.Serialize(new
        {
            templateId = id, scope = package.Kind, package.IncludeContent, schemaVersion = 2,
            includeUsersAndPermissions = false, includeExternalConnectionsMetadata = false,
            signature = _signer.Protect(Binding(id, snapshot))
        }, JsonOptions);
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteEntryAsync(archive, "template-manifest.json", manifest, ct);
            await WriteEntryAsync(archive, "snapshot.json", snapshot, ct);
            await WriteEntryAsync(archive, "excluded-secrets.json",
                """{"excluded":["vault","accounts","permissions","connections","jobs","authentication","webhooks"]}""", ct);
            foreach (var file in files)
            {
                var entry = archive.CreateEntry($"files/{file.VersionId:N}", CompressionLevel.NoCompression);
                await using var output = entry.Open();
                if (file.Length != 0) await blobs.ReadRangeAsync(file.VersionId, 0, file.Length, output, ct);
            }
        }
        if (stream.Length > MaxPackage) throw TooLarge();
        stream.Position = 0;
        return stream;
    }

    private static IEnumerable<TemplateFile> Files(TemplatePackage package) => package.Nodes
        .SelectMany(n => n.Collections).SelectMany(c => c.Items).Select(i => i.File).OfType<TemplateFile>();

    private static ValidationException TooLarge() => new("Template packages are limited to 256 MiB. Choose structure only or save smaller collections.");
    private static string Binding(Guid id, string snapshot) =>
        $"{id:D}/{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot)))}";

    public async Task<TemplateArchive> OpenAsync(TemplateRecord record, CancellationToken ct)
    {
        var stream = await ReadArchiveAsync(record.Id, ct);
        var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        try
        {
            using var manifest = JsonDocument.Parse(await ReadEntryAsync(archive, "template-manifest.json", ct));
            var root = manifest.RootElement;
            if (root.GetProperty("templateId").GetGuid() != record.Id)
                throw new InvalidDataException("Template identity mismatch.");
            if (root.GetProperty("schemaVersion").GetInt32() == 1)
            {
                // Legacy packages contain site settings only, even when IncludeContent was requested.
                var json = await ReadEntryAsync(archive, "site.json", ct);
                var expected = Sign(record.Id, json, root.GetProperty("includeContent").GetBoolean());
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected),
                    Encoding.ASCII.GetBytes(root.GetProperty("sha256Signature").GetString() ?? "")))
                    throw new InvalidDataException("Template signature is invalid.");
                var old = JsonSerializer.Deserialize<TemplateSite>(json, JsonOptions) ?? throw new InvalidDataException();
                return new(new("Site", false, [new(Guid.Empty, null, old.Title, old.Slug)],
                    old.Description, old.DefaultLocale, old.EnabledLocalesJson), archive);
            }
            var snapshot = await ReadEntryAsync(archive, "snapshot.json", ct);
            if (root.GetProperty("schemaVersion").GetInt32() != 2 ||
                _signer.Unprotect(root.GetProperty("signature").GetString() ?? "") != Binding(record.Id, snapshot))
                throw new InvalidDataException("Invalid template signature.");
            var package = JsonSerializer.Deserialize<TemplatePackage>(snapshot, JsonOptions) ?? throw new InvalidDataException();
            if (package.Kind != record.Kind || package.IncludeContent != record.IncludeContent || package.Nodes.Count == 0)
                throw new InvalidDataException("Template catalog mismatch.");
            foreach (var file in Files(package))
            {
                var entry = archive.GetEntry($"files/{file.VersionId:N}");
                if (entry?.Length != file.Length) throw new InvalidDataException("Missing or truncated template file.");
                await using var input = entry.Open();
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(input, ct));
                if (!actual.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Template file integrity validation failed.");
            }
            return new(package, archive);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    public async Task<Stream> ReadArchiveAsync(Guid templateId, CancellationToken ct)
    {
        var record = await records.GetByIdAsync(templateId, ct) ?? throw new KeyNotFoundException("Template not found.");
        if (record.Length > MaxPackage) throw TooLarge();
        var stream = new MemoryStream(checked((int)record.Length));
        await blobs.ReadRangeAsync(templateId, 0, record.Length, stream, ct);
        stream.Position = 0;
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        if (!hash.Equals(record.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Template archive integrity validation failed.");
        stream.Position = 0;
        return stream;
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string name, string value, CancellationToken ct)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        await writer.WriteAsync(value.AsMemory(), ct);
    }

    private static async Task<string> ReadEntryAsync(ZipArchive archive, string name, CancellationToken ct)
    {
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException("Template archive is missing a required entry.");
        await using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct);
    }

    private static string Sign(Guid id, string siteJson, bool includeContent)
    {
        var raw = Environment.GetEnvironmentVariable("TEMPLATE_SIGNING_KEY");
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("Template signing key is not configured.");
        byte[] key;
        try { key = Convert.FromBase64String(raw); }
        catch (FormatException) { throw new InvalidOperationException("Template signing key configuration is invalid."); }
        if (key.Length < 32) throw new InvalidOperationException("Template signing key must contain at least 256 bits.");
        try
        {
            var payload = Encoding.UTF8.GetBytes($"{id:D}\n{includeContent}\n{siteJson}");
            return Convert.ToHexString(HMACSHA256.HashData(key, payload)).ToLowerInvariant();
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private sealed record TemplateSite(string Slug, string Title, string? Description, string DefaultLocale,
        string EnabledLocalesJson, string CorsAllowedOriginsJson, bool AllowPublicPublishedRead);
}
