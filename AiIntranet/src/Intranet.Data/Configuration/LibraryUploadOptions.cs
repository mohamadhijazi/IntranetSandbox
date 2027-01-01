namespace Intranet.Data.Configuration;

public sealed class LibraryUploadOptions
{
    public const string SectionName = "LibraryUpload";
    public string[] AllowedExtensions { get; set; } =
    [
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp",
        ".docx", ".xlsx", ".pptx", ".zip",
        ".mp4", ".webm", ".html", ".htm", ".css", ".js", ".mjs",
        ".txt", ".csv", ".md", ".vtt", ".srt"
    ];
    public string[] BlockedExtensions { get; set; } = [".exe", ".dll", ".bat", ".cmd", ".ps1", ".vbs", ".scr", ".msi"];
    public long MaxUploadBytes { get; set; } = 10 * 1024 * 1024;
}
