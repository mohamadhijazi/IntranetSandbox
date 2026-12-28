using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class UserAccountStore(IDbConnectionFactory connections) : IUserAccountStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IdentitySql _sql = new(connections.CoreProvider);

    public async Task<UserEntity?> FindByNameAsync(string normalizedUserName, CancellationToken ct) =>
        (await ReadUsersAsync(ct)).FirstOrDefault(user => string.Equals(user.NormalizedUserName, normalizedUserName, StringComparison.Ordinal));

    public async Task<UserEntity?> FindByIdAsync(Guid userId, CancellationToken ct) =>
        (await ReadUsersAsync(ct)).FirstOrDefault(user => user.Id == userId);

    public async Task<UserEntity?> FindByExternalLoginAsync(string provider, string subject, CancellationToken ct) =>
        (await ReadUsersAsync(ct)).FirstOrDefault(user => user.ExternalLogins is not null && user.ExternalLogins.TryGetValue(provider, out var value) &&
            string.Equals(value, subject, StringComparison.Ordinal));

    public async Task UpsertAsync(UserEntity user, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payload = JsonSerializer.Serialize(user, JsonOptions);
        var id = user.Id.ToString("D");
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE Users SET PayloadJson = {_sql.Payload} WHERE Id = {_sql.Id}", new { Id = id, PayloadJson = payload }, cancellationToken: ct));
        if (updated == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO Users (Id, PayloadJson, CreatedUtc) VALUES {_sql.Values}",
                new { Id = id, PayloadJson = payload, CreatedUtc = user.CreatedUtc }, cancellationToken: ct));
    }

    private async Task<IReadOnlyList<UserEntity>> ReadUsersAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var payloads = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Users", cancellationToken: ct));
        return payloads.Select(payload => JsonSerializer.Deserialize<UserEntity>(payload, JsonOptions)).OfType<UserEntity>().ToArray();
    }
}
