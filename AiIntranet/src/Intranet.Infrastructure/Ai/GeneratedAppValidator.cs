using System.Text.RegularExpressions;

namespace Intranet.Infrastructure.Ai;

/// <summary>Rejects generated apps that can reach host credentials or unapproved remote code.</summary>
public static partial class GeneratedAppValidator
{
    [GeneratedRegex("document\\s*\\.\\s*cookie|window\\s*\\.\\s*parent\\s*\\.\\s*localStorage|\\beval\\s*\\(|new\\s+Function\\s*\\(|(?:src|href)\\s*=\\s*['\\\"]https?://|(?:api[_-]?key|secret|password)\\s*[:=]\\s*['\\\"][^'\\\"]{8,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenPatterns();

    [GeneratedRegex(@"\b(?:fetch|import|postMessage|sendBeacon|open)\s*\(|\b(?:XMLHttpRequest|WebSocket|EventSource|localStorage|sessionStorage|indexedDB)\b|<\s*(?:base|iframe|object|embed)\b|<script\b[^>]*\bsrc\s*=|<meta\b[^>]*http-equiv|\b(?:location|parent|top)\s*\.\s*(?:href|assign|replace|location|document)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DirectAccess();

    public static bool TryValidate(string html, out string error)
    {
        if (string.IsNullOrWhiteSpace(html) || html.Length > 1_000_000)
        {
            error = "Generated app content is empty or too large.";
            return false;
        }
        if (ForbiddenPatterns().IsMatch(html) || DirectAccess().IsMatch(html))
        {
            error = "Generated app contains a forbidden capability or credential pattern.";
            return false;
        }
        error = string.Empty;
        return true;
    }
}
