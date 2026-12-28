namespace Intranet.Data.Configuration;

public sealed class MediaOptions
{
    public const string SectionName = "Media";
    public long MaxInlineStreamFileSizeBytes { get; set; } = 524_288_000;
    public long MaxStreamSliceBytes { get; set; } = 4_194_304;
}
