using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class TranslationStore(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : ILocalizationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyDictionary<string, string>> GetLabelsAsync(string locale, Guid? siteId, string defaultLocale, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(cancellationToken);
        return rows.Where(row => (string.Equals(row.Locale, locale, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(row.Locale, defaultLocale, StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(row.Locale, "en", StringComparison.OrdinalIgnoreCase)) &&
                                 (row.SiteId is null || row.SiteId == siteId))
            .GroupBy(row => row.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key,
                group => group.OrderBy(row => LocaleRank(row.Locale, locale, defaultLocale))
                    .ThenByDescending(row => row.SiteId == siteId).First().Value,
                StringComparer.OrdinalIgnoreCase);
    }

    public async Task<string?> ResolveAsync(string key, string locale, string siteDefaultLocale, Guid? siteId, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(cancellationToken);
        return rows.Where(row => string.Equals(row.Key, key, StringComparison.OrdinalIgnoreCase) &&
                                 (row.SiteId is null || row.SiteId == siteId))
            .Where(row => LocaleRank(row.Locale, locale, siteDefaultLocale) < 3)
            .OrderBy(row => LocaleRank(row.Locale, locale, siteDefaultLocale))
            .ThenByDescending(row => row.SiteId == siteId)
            .Select(row => row.Value).FirstOrDefault();
    }

    public Task SaveAsync(TranslationEntry entry, CancellationToken cancellationToken) =>
        connections.CoreProvider == Intranet.Domain.Enums.DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await SaveCoreAsync(entry, token); return true; }, cancellationToken)
            : SaveCoreAsync(entry, cancellationToken);

    private async Task<IReadOnlyList<TranslationEntry>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Translations", cancellationToken: cancellationToken));
        return payloads.Select(payload => JsonSerializer.Deserialize<TranslationEntry>(payload, JsonOptions)).OfType<TranslationEntry>().ToArray();
    }

    private async Task SaveCoreAsync(TranslationEntry entry, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var key = $"{entry.SiteId?.ToString("D") ?? "global"}:{entry.Locale.ToLowerInvariant()}:{entry.Key}";
        object id = connections.CoreProvider == DatabaseProvider.Sqlite ? key :
            new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
        var payload = JsonSerializer.Serialize(entry, JsonOptions);
        var changed = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE Translations SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")} WHERE Id = @Id",
            new { Id = id, PayloadJson = payload }, cancellationToken: cancellationToken));
        if (changed == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO Translations (Id, PayloadJson, CreatedUtc) VALUES (@Id, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
                new { Id = id, PayloadJson = payload, CreatedUtc = entry.UpdatedUtc }, cancellationToken: cancellationToken));
    }

    private static int LocaleRank(string value, string requested, string siteDefault) =>
        string.Equals(value, requested, StringComparison.OrdinalIgnoreCase) ? 0 :
        string.Equals(value, siteDefault, StringComparison.OrdinalIgnoreCase) ? 1 :
        string.Equals(value, "en", StringComparison.OrdinalIgnoreCase) ? 2 : 3;
}
