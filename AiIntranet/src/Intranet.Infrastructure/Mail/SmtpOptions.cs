namespace Intranet.Infrastructure.Mail;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";
    public bool Enabled { get; set; } = true;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Security { get; set; } = "StartTls";
    public bool AllowInsecureForDevelopment { get; set; }
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "AI Intranet";
    public string? UserName { get; set; }
    public string? PasswordSecretRef { get; set; }
    public string[] AllowedRecipientDomains { get; set; } = [];
    public int MaxAttempts { get; set; } = 10;
}
