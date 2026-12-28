using Intranet.Domain.Enums;

namespace Intranet.Domain.Entities;

public sealed class AlternateAccessMapping
{
    public required Guid Id { get; init; }
    public required AamZone Zone { get; init; }
    public required string HostName { get; init; }
    public int Port { get; init; } = 443;
    public string Scheme { get; init; } = "https";
    public bool IsCanonical { get; init; }
    public bool RedirectToCanonical { get; init; }
    public string? TlsThumbprintOrPolicy { get; init; }
    public string AllowedAuthContext { get; init; } = "Any";
    public bool IsActive { get; set; } = true;
}
