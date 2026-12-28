namespace Intranet.Data.Configuration;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";
    public const int DefaultChunkSizeBytes = 2_097_152;

    public int ChunkSizeBytes { get; set; } = DefaultChunkSizeBytes;
}
