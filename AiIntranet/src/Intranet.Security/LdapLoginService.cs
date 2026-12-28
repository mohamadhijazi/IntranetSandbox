using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Novell.Directory.Ldap;

namespace Intranet.Security;

public sealed class LdapLoginService(IConfiguration configuration, ExternalLoginProvisioner provisioner, SetupAuthentication? setup = null)
{
    private static readonly Regex SafeLogin = new("^[A-Za-z0-9._@-]{1,128}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public async Task<ClaimsPrincipal?> AuthenticateAsync(string userName, string password, CancellationToken ct)
    {
        var settings = configuration.GetSection("Authentication:Ldap");
        var directory = setup?.Directory;
        if ((directory is null && !settings.GetValue<bool>("Enabled")) || string.IsNullOrWhiteSpace(password) || !SafeLogin.IsMatch(userName)) return null;
        var host = directory?.Host ?? settings["Host"];
        var dnTemplate = directory?.UserDnTemplate ?? settings["UserDnTemplate"];
        var mode = directory?.TlsMode ?? settings["TlsMode"] ?? "Ldaps";
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(dnTemplate) || !dnTemplate.Contains("{0}", StringComparison.Ordinal) ||
            mode is not ("Ldaps" or "StartTls")) return null;
        var port = directory?.Port ?? settings.GetValue<int?>("Port") ?? (mode == "Ldaps" ? 636 : 389);
        if (port is < 1 or > 65535 || mode == "Ldaps" && port != 636) return null;

        try
        {
            using var connection = new LdapConnection { SecureSocketLayer = mode == "Ldaps", ConnectionTimeout = 8_000 };
            await connection.ConnectAsync(host, port, ct);
            if (mode == "StartTls") await connection.StartTlsAsync(ct);
            await connection.BindAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, dnTemplate, userName), password, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            return null;
        }

        var provider = $"LDAP:{host.ToLowerInvariant()}";
        var principal = await provisioner.ProvisionAsync(provider, userName.ToUpperInvariant(), null, false, userName,
            directory?.AutoProvision ?? settings.GetValue("AutoProvision", true), false, ct);
        return principal;
    }
}
