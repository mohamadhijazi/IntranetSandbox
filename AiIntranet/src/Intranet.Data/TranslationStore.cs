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
        var rows = (await ReadAsync(cancellationToken)).Where(row => row.SiteId is null || row.SiteId == siteId).ToArray();
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Apply less specific values first. A site override wins within each locale.
        foreach (var requested in new[] { "en-US", defaultLocale, locale })
        {
            var language = UiLabels.Language(requested);
            if (UiLabels.Supports(language))
                foreach (var (key, value) in UiLabels.For(language)) labels[key] = value;
            foreach (var code in new[] { language, requested }.Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var row in rows.Where(row => string.Equals(row.Locale, code, StringComparison.OrdinalIgnoreCase))
                             .OrderBy(row => row.SiteId.HasValue))
                    labels[row.Key] = row.Value;
        }
        return labels;
    }

    public async Task<string?> ResolveAsync(string key, string locale, string siteDefaultLocale, Guid? siteId, CancellationToken cancellationToken) =>
        (await GetLabelsAsync(locale, siteId, siteDefaultLocale, cancellationToken)).GetValueOrDefault(key);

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

}
