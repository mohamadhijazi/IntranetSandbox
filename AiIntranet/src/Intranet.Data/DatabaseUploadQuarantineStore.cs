using System.Data.Common;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class DatabaseUploadQuarantineStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : IUploadQuarantineStore
{
    public Task BeginAsync(Guid uploadId, CancellationToken ct) => WriteAsync(async token =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(token);
        await connection.ExecuteAsync(new CommandDefinition("DELETE FROM UploadQuarantineChunks WHERE UploadId = @Id", new { Id = uploadId }, cancellationToken: token));
    }, ct);

    public Task AppendAsync(Guid uploadId, int chunkIndex, ReadOnlyMemory<byte> bytes, CancellationToken ct) => WriteAsync(async token =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(token);
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO UploadQuarantineChunks (UploadId, ChunkIndex, Data) VALUES (@Id, @Index, @Data)",
            new { Id = uploadId, Index = chunkIndex, Data = bytes.ToArray() }, cancellationToken: token));
    }, ct);

    public async Task<Stream> OpenReadAsync(Guid uploadId, CancellationToken ct)
    {
        var connection = await connections.CreateCoreConnectionAsync(ct);
        var command = connection.CreateCommand();
        command.CommandText = "SELECT Data FROM UploadQuarantineChunks WHERE UploadId = @Id ORDER BY ChunkIndex";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "Id";
        new GuidStringTypeHandler().SetValue(parameter, uploadId);
        command.Parameters.Add(parameter);
        try
        {
            var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, ct);
            return new QuarantineReadStream(connection, command, reader);
        }
        catch
        {
            await command.DisposeAsync(); await connection.DisposeAsync(); throw;
        }
    }

    public Task DeleteAsync(Guid uploadId, CancellationToken ct) => WriteAsync(async token =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(token);
        await connection.ExecuteAsync(new CommandDefinition("DELETE FROM UploadQuarantineChunks WHERE UploadId = @Id", new { Id = uploadId }, cancellationToken: token));
    }, ct);

    private Task WriteAsync(Func<CancellationToken, Task> write, CancellationToken ct) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? gate.RunAsync(async token => { await write(token); return true; }, ct)
        : write(ct);

    private sealed class QuarantineReadStream(DbConnection connection, DbCommand command, DbDataReader reader) : Stream
    {
        private byte[] _chunk = [];
        private int _offset;
        private bool _ended;
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.Length == 0) return 0;
            var written = 0;
            while (written < buffer.Length)
            {
                if (_offset == _chunk.Length)
                {
                    if (_ended || !await reader.ReadAsync(cancellationToken)) { _ended = true; break; }
                    _chunk = await reader.GetFieldValueAsync<byte[]>(0, cancellationToken); _offset = 0;
                }
                var count = Math.Min(buffer.Length - written, _chunk.Length - _offset);
                _chunk.AsMemory(_offset, count).CopyTo(buffer[written..]); _offset += count; written += count;
            }
            return written;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        protected override void Dispose(bool disposing) { if (disposing) { reader.Dispose(); command.Dispose(); connection.Dispose(); } base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { await reader.DisposeAsync(); await command.DisposeAsync(); await connection.DisposeAsync(); GC.SuppressFinalize(this); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
