using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

/// <summary>Portable rebuildable search index persisted in the configured core database.</summary>
public sealed class DatabaseSearchIndexAdapter(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : ISearchIndexAdapter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task IndexDocumentAsync(SearchDocument document, CancellationToken cancellationToken) => WriteAsync(async ct =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = JsonSerializer.Serialize(document, JsonOptions);
        var id = DbGuid(document.Id);
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE SearchDocuments SET PayloadJson = {JsonParameter.Sql(connection, "@PayloadJson")}, SiteId = @SiteId, UpdatedUtc = @UpdatedUtc WHERE Id = @Id",
            new { Id = id, SiteId = DbGuid(document.SiteId), UpdatedUtc = document.UpdatedUtc, PayloadJson = payload }, cancellationToken: ct));
        if (updated == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO SearchDocuments (Id, SiteId, PayloadJson, UpdatedUtc) VALUES (@Id, @SiteId, {JsonParameter.Sql(connection, "@PayloadJson")}, @UpdatedUtc)",
                new { Id = id, SiteId = DbGuid(document.SiteId), UpdatedUtc = document.UpdatedUtc, PayloadJson = payload }, cancellationToken: ct));
    }, cancellationToken);

    public Task DeleteDocumentAsync(Guid documentId, CancellationToken cancellationToken) => WriteAsync(async ct =>
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("DELETE FROM SearchDocuments WHERE Id = @Id",
            new { Id = DbGuid(documentId) }, cancellationToken: ct));
    }, cancellationToken);

    public async Task<IReadOnlyList<SearchDocument>> SearchAsync(string query, IReadOnlySet<string> principalIds,
        bool includeDrafts, CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM SearchDocuments ORDER BY UpdatedUtc DESC", cancellationToken: cancellationToken));
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return payloads.Select(payload => JsonSerializer.Deserialize<SearchDocument>(payload, JsonOptions)).OfType<SearchDocument>()
            .Where(document => includeDrafts || string.Equals(document.PublishStatus, "Published", StringComparison.OrdinalIgnoreCase))
            .Where(document => document.AllowedPrincipals.Count == 0 || document.AllowedPrincipals.Any(principalIds.Contains))
            .Where(document => words.Length == 0 || words.All(word => document.Title.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                                                                     document.Text.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .Take(100).ToArray();
    }

    public async Task<bool> GetHealthAsync(CancellationToken cancellationToken)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: cancellationToken)) == 1;
    }

    private Task WriteAsync(Func<CancellationToken, Task> operation, CancellationToken ct) =>
        connections.CoreProvider == DatabaseProvider.Sqlite
            ? writeGate.RunAsync(async token => { await operation(token); return true; }, ct)
            : operation(ct);

    private object DbGuid(Guid value) => connections.CoreProvider is DatabaseProvider.Sqlite or DatabaseProvider.MySql
        ? value.ToString("D") : value;
}
