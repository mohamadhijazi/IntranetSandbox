using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class PersonalAccessTokenStore(IDbConnectionFactory connections) : IPersonalAccessTokenStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task AddAsync(PersonalAccessToken token, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO PersonalAccessTokens (Id, Prefix, TokenHash, PayloadJson, CreatedUtc) VALUES (@Id, @Prefix, @TokenHash, {JsonParameter.Sql(connection, "@PayloadJson")}, @CreatedUtc)",
            new { Id = token.Id, token.Prefix, token.TokenHash, PayloadJson = JsonSerializer.Serialize(token, JsonOptions), CreatedUtc = DateTimeOffset.UtcNow },
            cancellationToken: ct));
    }

    public async Task<PersonalAccessToken?> FindByPrefixAsync(string prefix, CancellationToken ct)
    {
        var normalizedPrefix = prefix.Trim().ToLowerInvariant();
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM PersonalAccessTokens WHERE Prefix = @Prefix", new { Prefix = normalizedPrefix }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<PersonalAccessToken>(payload, JsonOptions);
    }
}
