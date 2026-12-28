using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Intranet.Application.Abstractions;

namespace Intranet.Infrastructure.Libraries;

/// <summary>Extracts searchable text in memory with input and decompression bounds; never writes temp files.</summary>
public sealed partial class BoundedTextExtractor : ITextExtractor
{
    private const int MaxInputBytes = 32 * 1024 * 1024;
    private const int MaxExtractedCharacters = 2_000_000;

    public async Task<string> ExtractTextAsync(string fileName, Stream source, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is ".txt" or ".csv" or ".md" or ".markdown" or ".html" or ".htm")
        {
            var text = await ReadBoundedTextAsync(source, cancellationToken);
            return extension is ".html" or ".htm" ? HtmlText(text) : extension is ".md" or ".markdown" ? MarkdownText(text) : text;
        }

        if (extension == ".pdf")
        {
            var bytes = await ReadBoundedBytesAsync(source, cancellationToken);
            return PdfLiteralText(bytes);
        }

        if (extension is ".docx" or ".xlsx" or ".pptx")
        {
            var bytes = await ReadBoundedBytesAsync(source, cancellationToken);
            await using var memory = new MemoryStream(bytes, writable: false);
            using var archive = new ZipArchive(memory, ZipArchiveMode.Read, leaveOpen: false);
            var output = new StringBuilder();
            var expanded = 0L;
            foreach (var entry in archive.Entries.Where(entry => entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Length > 4 * 1024 * 1024 || expanded + entry.Length > 24 * 1024 * 1024) continue;
                expanded += entry.Length;
                await using var stream = entry.Open();
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    MaxCharactersInDocument = MaxExtractedCharacters, Async = true
                });
                var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
                foreach (var value in document.DescendantNodes().OfType<XText>())
                {
                    if (output.Length >= MaxExtractedCharacters) break;
                    if (!string.IsNullOrWhiteSpace(value.Value)) output.Append(value.Value).Append(' ');
                }
            }
            return Limit(output.ToString());
        }

        throw new NotSupportedException("The file type does not support text extraction.");
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(Stream source, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[32 * 1024];
        while (true)
        {
            var read = await source.ReadAsync(chunk.AsMemory(), cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > MaxInputBytes) throw new InvalidDataException("Text extraction input exceeds the configured memory bound.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        return buffer.ToArray();
    }

    private static async Task<string> ReadBoundedTextAsync(Stream source, CancellationToken cancellationToken)
    {
        var bytes = await ReadBoundedBytesAsync(source, cancellationToken);
        return Limit(Encoding.UTF8.GetString(bytes));
    }

    private static string HtmlText(string html)
    {
        var safe = ScriptStyle().Replace(html, " ");
        return Limit(WebUtility.HtmlDecode(Tags().Replace(safe, " ")));
    }

    private static string MarkdownText(string markdown) => Limit(MarkdownSyntax().Replace(markdown, " "));

    private static string PdfLiteralText(byte[] pdfBytes)
    {
        var raw = Encoding.Latin1.GetString(pdfBytes);
        var output = new StringBuilder();
        foreach (Match match in PdfText().Matches(raw))
        {
            var value = match.Groups[1].Value.Replace("\\(", "(", StringComparison.Ordinal)
                .Replace("\\)", ")", StringComparison.Ordinal).Replace("\\n", " ", StringComparison.Ordinal);
            output.Append(value).Append(' ');
            if (output.Length >= MaxExtractedCharacters) break;
        }
        return Limit(output.ToString());
    }

    private static string Limit(string value) => value.Length <= MaxExtractedCharacters ? value : value[..MaxExtractedCharacters];

    [GeneratedRegex("(?is)<(script|style)\\b[^>]*>.*?</\\1>", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptStyle();
    [GeneratedRegex("(?s)<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex Tags();
    [GeneratedRegex("(?m)(^#{1,6}\\s*|[*_`~>\\[\\]()]|!|\\|)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownSyntax();
    [GeneratedRegex("\\(([^()]*(?:\\\\\\.[^()]*)*)\\)\\s*T[jJ]", RegexOptions.CultureInvariant)]
    private static partial Regex PdfText();
}
