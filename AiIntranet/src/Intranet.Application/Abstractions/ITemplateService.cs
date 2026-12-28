using Intranet.Domain.Entities;

namespace Intranet.Application.Abstractions;

public interface ITemplateService
{
    Task SaveAsync(TemplateRecord record, TemplatePackage package, CancellationToken ct);
    Task<Stream> PackAsync(Guid id, TemplatePackage package, CancellationToken ct);
    Task<Stream> ReadArchiveAsync(Guid templateId, CancellationToken ct);
    Task<TemplateArchive> OpenAsync(TemplateRecord record, CancellationToken ct);
}

public sealed class TemplateArchive(TemplatePackage package, System.IO.Compression.ZipArchive? archive = null) : IDisposable
{
    public TemplatePackage Package { get; } = package;
    public Stream OpenFile(Guid versionId) => archive?.GetEntry($"files/{versionId:N}")?.Open()
        ?? throw new InvalidDataException("Missing template document.");
    public void Dispose() => archive?.Dispose();
}
