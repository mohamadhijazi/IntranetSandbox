using System.Text;
using System.Text.Encodings.Web;

namespace Intranet.Infrastructure.Mail;

public static class MailTemplateRenderer
{
    public static (string Subject, string Html, string Text) Notification(string title, string body, string itemUrl, string siteTitle)
    {
        var safeTitle = HtmlEncoder.Default.Encode(title);
        var safeBody = HtmlEncoder.Default.Encode(body).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "<br>", StringComparison.Ordinal);
        var safeSite = HtmlEncoder.Default.Encode(siteTitle);
        var safeUrl = SafeLink(itemUrl);
        var html = $"<!doctype html><html><body><main><h1>{safeTitle}</h1><p>{safeBody}</p><p><a href=\"{safeUrl}\">Open in {safeSite}</a></p></main></body></html>";
        var text = new StringBuilder().AppendLine(title).AppendLine().AppendLine(body).AppendLine().AppendLine($"{siteTitle}: {itemUrl}").ToString();
        return (StripHeaderBreaks(title), html, text);
    }

    private static string SafeLink(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        ? HtmlEncoder.Default.Encode(uri.AbsoluteUri) : "#";

    private static string StripHeaderBreaks(string value) => value.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
