using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Web.WebDav;

// Reuse the normal validation, malware scanning and quota pipeline for server-side copies.
internal sealed class VersionReadStream(IStorageProvider storage, LibraryFileVersion version) : Stream
{
    private readonly MemoryStream _window = new(1024 * 1024);
    private long _position;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => version.SizeBytes;
    public override long Position { get => _position; set => throw new NotSupportedException(); }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty || _position == Length) return 0;
        if (_window.Position == _window.Length)
        {
            _window.SetLength(0);
            var count = Math.Min(_window.Capacity, Length - _position);
            await storage.ReadRangeAsync(version.Id, _position, count, _window, cancellationToken);
            if (_window.Length != count) throw new EndOfStreamException("The file content is incomplete.");
            _window.Position = 0;
        }
        var read = _window.Read(buffer.Span);
        _position += read;
        return read;
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    protected override void Dispose(bool disposing) { if (disposing) _window.Dispose(); base.Dispose(disposing); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
