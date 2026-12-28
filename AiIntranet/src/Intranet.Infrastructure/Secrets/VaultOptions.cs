namespace Intranet.Infrastructure.Secrets;

public sealed class VaultOptions
{
    public const string SectionName = "Vault";

    public bool Enabled { get; set; }
    public string? Address { get; set; }
    public string Mount { get; set; } = "secret";
    public string? Token { get; set; }
    public string? RoleId { get; set; }
    public string? SecretId { get; set; }
}
