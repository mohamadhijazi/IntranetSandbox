using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Data.Configuration;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;
using Microsoft.Extensions.Options;

namespace Intranet.Data;

public sealed class DatabaseBlobChunkStore(
    IDbConnectionFactory connectionFactory,
    ISqliteWriteGate sqliteWriteGate,
    IOptions<StorageOptions> options) : IBlobChunkStore
{
    private const int CommandTimeoutSeconds = 30;
    private readonly int _chunkSize = options.Value.ChunkSizeBytes > 0
        ? options.Value.ChunkSizeBytes
        : StorageOptions.DefaultChunkSizeBytes;

    public async Task WriteStreamAsync(Guid fileVersionId, Stream source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
        {
            throw new ArgumentException("The source stream must be readable.", nameof(source));
        }

        if (connectionFactory.CoreProvider == DatabaseProvider.Sqlite)
        {
            await sqliteWriteGate.RunAsync(async gateToken =>
            {
                await WriteCoreAsync(fileVersionId, source, gateToken);
                return true;
            }, ct);
            return;
        }

        await WriteCoreAsync(fileVersionId, source, ct);
    }

    public async Task ReadRangeAsync(Guid fileVersionId, long offset, long length, Stream destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (offset < 0 || length < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Range offset and length must be non-negative.");
        }

        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        if (length == 0)
        {
            return;
        }

        var rangeEnd = checked(offset + length);
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        const string sql = """
            SELECT FileVersionId, ChunkIndex, ByteOffset, Length, Sha256, Data
            FROM FileChunks
            WHERE FileVersionId = @FileVersionId
              AND ByteOffset < @RangeEnd
              AND ByteOffset + Length > @RangeStart
            ORDER BY ChunkIndex
            """;
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = CommandTimeoutSeconds;
        if (connectionFactory.CoreProvider == DatabaseProvider.Sqlite)
        {
            command.CommandText = sql.Replace("FileVersionId = @FileVersionId", "FileVersionId = @FileVersionId COLLATE NOCASE", StringComparison.Ordinal);
            AddParameter(command, "FileVersionId", fileVersionId.ToString("D"), DbType.String);
        }
        else AddParameter(command, "FileVersionId", fileVersionId, DbType.Guid);
        AddParameter(command, "RangeStart", offset, DbType.Int64);
        AddParameter(command, "RangeEnd", rangeEnd, DbType.Int64);

        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        while (await reader.ReadAsync(ct))
        {
            var chunkOffset = reader.GetInt64(2);
            var chunkLength = reader.GetInt32(3);
            var overlapStart = Math.Max(offset, chunkOffset);
            var overlapEnd = Math.Min(rangeEnd, chunkOffset + chunkLength);
            var skip = checked((int)(overlapStart - chunkOffset));
            var count = checked((int)(overlapEnd - overlapStart));
            var data = await reader.GetFieldValueAsync<byte[]>(5, ct);
            await destination.WriteAsync(data.AsMemory(skip, count), ct);
        }
    }

    private async Task WriteCoreAsync(Guid fileVersionId, Stream source, CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var deleteParameters = new DynamicParameters();
        deleteParameters.Add("FileVersionId", fileVersionId);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM FileChunks WHERE FileVersionId = @FileVersionId",
            deleteParameters,
            transaction,
            CommandTimeoutSeconds,
            cancellationToken: ct));

        var buffer = new byte[_chunkSize];
        long offset = 0;
        var chunkIndex = 0;
        while (true)
        {
            var count = await FillChunkAsync(source, buffer, ct);
            if (count == 0)
            {
                break;
            }

            var data = buffer.AsSpan(0, count).ToArray();
            var chunk = new FileChunk
            {
                FileVersionId = fileVersionId,
                ChunkIndex = chunkIndex,
                ByteOffset = offset,
                Length = count,
                Sha256 = Convert.ToHexString(SHA256.HashData(data)),
                Data = data
            };
            var insertParameters = new DynamicParameters();
            insertParameters.Add("FileVersionId", chunk.FileVersionId);
            insertParameters.Add("ChunkIndex", chunk.ChunkIndex, DbType.Int32);
            insertParameters.Add("ByteOffset", chunk.ByteOffset, DbType.Int64);
            insertParameters.Add("Length", chunk.Length, DbType.Int32);
            insertParameters.Add("Sha256", chunk.Sha256, DbType.String);
            insertParameters.Add("Data", chunk.Data, DbType.Binary);
            await connection.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO FileChunks (FileVersionId, ChunkIndex, ByteOffset, Length, Sha256, Data)
                VALUES (@FileVersionId, @ChunkIndex, @ByteOffset, @Length, @Sha256, @Data)
                """,
                insertParameters,
                transaction,
                CommandTimeoutSeconds,
                cancellationToken: ct));

            offset += count;
            chunkIndex++;
            if (count < buffer.Length)
            {
                break;
            }
        }

        await transaction.CommitAsync(ct);
    }

    private static async Task<int> FillChunkAsync(Stream source, byte[] buffer, CancellationToken ct)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = await source.ReadAsync(buffer.AsMemory(filled), ct);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled;
    }

    private static void AddParameter(DbCommand command, string name, object value, DbType type)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = $"@{name}";
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
