using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Infrastructure.Templates;

public sealed class TemplateService(ISiteCollectionStore sites, ITemplateRecordStore records, IStorageProvider blobs) : ITemplateService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<TemplateRecord> ExportAsync(Guid siteId, bool includeContent, CancellationToken ct)
    {
        var site = await sites.GetByIdAsync(siteId, ct) ?? throw new KeyNotFoundException("Site not found.");
        var templateId = Guid.NewGuid();
        var created = DateTimeOffset.UtcNow;
        var siteJson = JsonSerializer.Serialize(new
        {
            site.Id, site.Slug, site.Title, site.Description, site.DefaultLocale,
            site.EnabledLocalesJson, site.CorsAllowedOriginsJson, site.AllowPublicPublishedRead
        }, JsonOptions);
        var signature = Sign(templateId, siteJson, includeContent);
        var manifest = JsonSerializer.Serialize(new
        {
            TemplateId = templateId, Scope = "Site", IncludeContent = includeContent,
            IncludeUsersAndPermissions = false, IncludeExternalConnectionsMetadata = false,
            SchemaVersion = 1, CreatedUtc = created, Sha256Signature = signature
        }, JsonOptions);

        await using var archiveStream = new MemoryStream();
        using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteEntryAsync(archive, "template-manifest.json", manifest, ct);
            await WriteEntryAsync(archive, "site.json", siteJson, ct);
            await WriteEntryAsync(archive, "excluded-secrets.json", "{\"excluded\":[\"vault-references\",\"connection-strings\",\"personal-access-tokens\",\"smtp-passwords\",\"webhook-secrets\",\"ai-api-keys\"]}", ct);
        }
        archiveStream.Position = 0;
        var sha = Convert.ToHexString(await SHA256.HashDataAsync(archiveStream, ct)).ToLowerInvariant();
        archiveStream.Position = 0;
        var record = new TemplateRecord { Id = templateId, SourceSiteId = siteId, Name = site.Slug,
            Length = archiveStream.Length, Sha256 = sha, CreatedUtc = created };
        await records.SaveAsync(record, ct);
        await blobs.WriteStreamAsync(templateId, archiveStream, ct);
        return record;
    }

    public async Task RestoreAsync(Guid templateId, string newSlug, string newTitle, Guid contentDatabaseId, Guid ownerUserId, CancellationToken ct)
    {
        var record = await records.GetByIdAsync(templateId, ct) ?? throw new KeyNotFoundException("Template not found.");
        await using var data = new MemoryStream(checked((int)record.Length));
        await blobs.ReadRangeAsync(templateId, 0, record.Length, data, ct);
        data.Position = 0;
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(data, ct)).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(record.Sha256)))
            throw new InvalidDataException("Template archive integrity validation failed.");
        data.Position = 0;
        using var archive = new ZipArchive(data, ZipArchiveMode.Read);
        var manifest = await ReadEntryAsync(archive, "template-manifest.json", ct);
        var siteJson = await ReadEntryAsync(archive, "site.json", ct);
        using var manifestDocument = JsonDocument.Parse(manifest);
        var root = manifestDocument.RootElement;
        var signedId = root.GetProperty("templateId").GetGuid();
        var content = root.GetProperty("includeContent").GetBoolean();
        var provided = root.GetProperty("sha256Signature").GetString() ?? string.Empty;
        var expected = Sign(signedId, siteJson, content);
        if (signedId != templateId || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(provided), Encoding.ASCII.GetBytes(expected)))
            throw new InvalidDataException("Template signature is invalid.");
        var source = JsonSerializer.Deserialize<TemplateSite>(siteJson, JsonOptions) ?? throw new InvalidDataException("Template site data is invalid.");
        await sites.CreateAsync(new SiteCollection
        {
            Id = Guid.NewGuid(), Slug = newSlug, Title = newTitle, Description = source.Description,
            ContentDatabaseId = contentDatabaseId, DefaultLocale = source.DefaultLocale,
            EnabledLocalesJson = source.EnabledLocalesJson, CorsAllowedOriginsJson = "[]",
            AllowPublicPublishedRead = false
        }, ownerUserId, ct);
    }

    public async Task<Stream> ReadArchiveAsync(Guid templateId, CancellationToken ct)
    {
        var record = await records.GetByIdAsync(templateId, ct) ?? throw new KeyNotFoundException("Template not found.");
        var stream = new MemoryStream(checked((int)record.Length));
        await blobs.ReadRangeAsync(templateId, 0, record.Length, stream, ct);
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
