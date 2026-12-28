using System.Data.Common;
using System.Text.RegularExpressions;
using Intranet.Application.Abstractions;
using Intranet.Data.Abstractions;
using Intranet.Data.Configuration;
using Intranet.Domain.Enums;
using Microsoft.Extensions.Options;

namespace Intranet.Providers;

/// <summary>Uses the separately referenced RotationAdmin connection; app credentials are never promoted.</summary>
public sealed class DatabaseCredentialRotator(
    DatabaseProvider provider,
    IDbDialectAdapter dialect,
    ISecretProvider secrets,
    IOptions<DatabaseProviderOptions> options) : IDbCredentialRotator
{
    public DatabaseProvider Provider => provider;

    public Task SetSlotPasswordAsync(string accountName, CredentialSlot slot, string password, CancellationToken ct) =>
        ExecuteAsync(BuildSetPassword(accountName, slot, password), ct);

    public Task RevokeSlotAsync(string accountName, CredentialSlot slot, CancellationToken ct) =>
        ExecuteAsync(BuildRevoke(accountName, slot), ct);

    private async Task ExecuteAsync(string sql, CancellationToken ct)
    {
        var secretRef = options.Value.RotationAdminSecretRef;
        if (string.IsNullOrWhiteSpace(secretRef))
            throw new InvalidOperationException("The rotation administrator secret reference is not configured.");
        var adminConnectionString = await secrets.GetSecretAsync(secretRef, ct);
        await using var connection = dialect.ProviderFactory.CreateConnection()
            ?? throw new InvalidOperationException("The database provider could not create a rotation connection.");
        connection.ConnectionString = adminConnectionString;
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 30;
        await command.ExecuteNonQueryAsync(ct);
    }

    private string BuildSetPassword(string accountName, CredentialSlot slot, string password)
    {
        var login = QuoteIdentifier(GetLoginName(accountName, slot));
        var literal = QuoteLiteral(password);
        return provider switch
        {
            DatabaseProvider.Postgres => $"ALTER ROLE {login} WITH LOGIN PASSWORD {literal}",
            DatabaseProvider.SqlServer => $"ALTER LOGIN {login} WITH PASSWORD = {literal}; ALTER LOGIN {login} ENABLE",
            DatabaseProvider.MySql => $"ALTER USER {QuoteLiteral(GetLoginName(accountName, slot))}@'%' IDENTIFIED BY {literal} ACCOUNT UNLOCK",
            _ => throw new NotSupportedException("Credential login rotation is only supported by server database providers.")
        };
    }

    private string BuildRevoke(string accountName, CredentialSlot slot)
    {
        var login = QuoteIdentifier(GetLoginName(accountName, slot));
        return provider switch
        {
            DatabaseProvider.Postgres => $"ALTER ROLE {login} NOLOGIN",
            DatabaseProvider.SqlServer => $"ALTER LOGIN {login} DISABLE",
            DatabaseProvider.MySql => $"ALTER USER {QuoteLiteral(GetLoginName(accountName, slot))}@'%' ACCOUNT LOCK",
            _ => throw new NotSupportedException("Credential login rotation is only supported by server database providers.")
        };
    }

    private string QuoteIdentifier(string name)
    {
        if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_-]{0,62}$", RegexOptions.CultureInvariant))
            throw new ArgumentException("Managed database account names must use safe identifier characters.", nameof(name));
        return provider switch
        {
            DatabaseProvider.Postgres => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"",
            DatabaseProvider.SqlServer => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]",
            DatabaseProvider.MySql => "`" + name.Replace("`", "``", StringComparison.Ordinal) + "`",
            _ => throw new NotSupportedException()
        };
    }

    private string QuoteLiteral(string value) => provider == DatabaseProvider.SqlServer
        ? "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'"
        : "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string GetLoginName(string accountName, CredentialSlot slot) => $"{accountName}_{slot switch { CredentialSlot.SlotA => "a", _ => "b" }}";
}
