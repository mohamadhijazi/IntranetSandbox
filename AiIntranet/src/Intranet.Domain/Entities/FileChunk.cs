namespace Intranet.Domain.Entities;

public sealed class FileChunk
{
    public required Guid FileVersionId { get; init; }
    public required int ChunkIndex { get; init; }
    public required long ByteOffset { get; init; }
    public required int Length { get; init; }
    public required string Sha256 { get; init; }
    public required byte[] Data { get; init; }
}
