using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Intranet.Infrastructure.Mail;

public sealed partial class SmtpMailDispatcher(
    IMailQueueStore queue,
    Intranet.Data.PortalStore store,
    ISecretProvider secrets,
    IOptions<SmtpOptions> options,
    IHostEnvironment environment,
    ILogger<SmtpMailDispatcher> logger) : IMailDispatchService
{
    private static readonly Regex EmailPattern = EmailAddressPattern();

    public async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var settings = await store.SettingAsync<SmtpOptions>("smtp", cancellationToken) ?? options.Value;
        if (!settings.Enabled || string.IsNullOrWhiteSpace(settings.Host)) return;
        foreach (var entry in await queue.GetDueAsync(DateTimeOffset.UtcNow, 25, cancellationToken))
        {
            entry.Status = "Sending";
            entry.AttemptCount++;
            await queue.SaveAsync(entry, cancellationToken);
            try
            {
                await SendAsync(entry, settings, cancellationToken);
                entry.Status = "Sent";
                entry.SentUtc = DateTimeOffset.UtcNow;
                entry.LastErrorCode = null;
                entry.NextAttemptUtc = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                entry.Status = entry.AttemptCount >= Math.Clamp(settings.MaxAttempts, 1, 20) ? "DeadLetter" : "Retrying";
                entry.LastErrorCode = "SMTP_SEND_FAILED";
                entry.NextAttemptUtc = entry.Status == "Retrying"
                    ? DateTimeOffset.UtcNow.AddSeconds(Math.Min(3600, 30 * Math.Pow(2, entry.AttemptCount - 1))) : null;
                logger.LogWarning("Mail queue delivery failed ({ExceptionType}).", exception.GetType().Name);
            }
            await queue.SaveAsync(entry, cancellationToken);
        }
    }

    private async Task SendAsync(MailQueueEntry entry, SmtpOptions settings, CancellationToken cancellationToken)
    {
        if (Uri.CheckHostName(settings.Host) != UriHostNameType.Dns || settings.Port is < 1 or > 65535)
            throw new InvalidOperationException("SMTP configuration is invalid.");
        var from = MailboxAddress.Parse(settings.FromAddress);
        var allowedDomains = settings.AllowedRecipientDomains.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parsedRecipients = entry.Recipients.Select(MailboxAddress.Parse).ToArray();
        if (allowedDomains.Count == 0 || parsedRecipients.Length == 0 || entry.Recipients.Any(address =>
                address.Contains('\r') || address.Contains('\n') || !EmailPattern.IsMatch(address)) ||
            parsedRecipients.Any(mailbox => !allowedDomains.Contains(mailbox.Domain)))
            throw new InvalidOperationException("Recipient policy rejected the message.");

        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.FromName, from.Address));
        foreach (var recipient in parsedRecipients) message.To.Add(recipient);
        message.Subject = entry.Subject.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        message.Body = new BodyBuilder { HtmlBody = entry.HtmlBody, TextBody = entry.TextBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 10_000 };
        var security = settings.Security.ToLowerInvariant() switch
        {
            "ssl" or "sslonconnect" => SecureSocketOptions.SslOnConnect,
            "starttlswhenavailable" => SecureSocketOptions.StartTlsWhenAvailable,
            "starttls" => SecureSocketOptions.StartTls,
            "none" when environment.IsDevelopment() && settings.AllowInsecureForDevelopment && settings.Host is ("mailpit" or "localhost" or "127.0.0.1") => SecureSocketOptions.None,
            _ => throw new InvalidOperationException("SMTP transport security must use TLS.")
        };
        await client.ConnectAsync(settings.Host, settings.Port, security, cancellationToken);
        if (!string.IsNullOrWhiteSpace(settings.UserName))
        {
            if (string.IsNullOrWhiteSpace(settings.PasswordSecretRef)) throw new InvalidOperationException("SMTP credentials are not configured.");
            var password = await secrets.GetSecretAsync(settings.PasswordSecretRef, cancellationToken);
            await client.AuthenticateAsync(settings.UserName, password, cancellationToken);
        }
        await client.SendAsync(new MailKit.SendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }

    [GeneratedRegex("^[^\\s@<>]+@[^\\s@<>]+\\.[^\\s@<>]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailAddressPattern();
}
