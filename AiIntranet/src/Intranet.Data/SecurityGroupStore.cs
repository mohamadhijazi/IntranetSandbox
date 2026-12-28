using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Data;

public sealed class SecurityGroupStore(IDbConnectionFactory connections) : ISecurityGroupStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<Guid>> GetUserGroupIdsAsync(Guid userId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM UserGroups", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<UserGroupMembership>(row, JsonOptions))
            .Where(membership => membership?.UserId == userId).Select(membership => membership!.GroupId).ToArray();
    }

    public async Task<SecurityGroup?> GetGroupByIdAsync(Guid groupId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition($"SELECT PayloadJson FROM {_sql.Groups} WHERE Id = @Id", new { Id = groupId }, cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<SecurityGroup>(row, JsonOptions)).FirstOrDefault(group => group?.Id == groupId);
    }

    public async Task<IReadOnlyList<SecurityGroup>> GetGroupsAsync(CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition($"SELECT PayloadJson FROM {_sql.Groups}", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<SecurityGroup>(row, JsonOptions)).Where(group => group is not null).Select(group => group!).ToArray();
    }

    public async Task<Guid> CreateGroupAsync(SecurityGroup group, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO {_sql.Groups} (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
            new { Id = group.Id, PayloadJson = JsonSerializer.Serialize(group, JsonOptions), group.CreatedUtc }, cancellationToken: ct));
        return group.Id;
    }

    public async Task<bool> UpdateGroupAsync(SecurityGroup group, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            $"UPDATE {_sql.Groups} SET PayloadJson = {_sql.Payload} WHERE Id = @Id",
            new { Id = group.Id, PayloadJson = JsonSerializer.Serialize(group, JsonOptions) }, cancellationToken: ct));
        return affected > 0;
    }

    public async Task<bool> DeleteGroupAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var affected = await connection.ExecuteAsync(new CommandDefinition(
            $"DELETE FROM {_sql.Groups} WHERE Id = @Id", new { Id = id }, cancellationToken: ct));
        return affected > 0;
    }

    public async Task<SecurableObject?> GetSecurableObjectAsync(Guid objectId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<SecurableObject>(new CommandDefinition(
            "SELECT Id, ObjectType AS Type, ParentId, SiteId, HasUniquePermissions FROM SecurableObjects WHERE Id = @Id",
            new { Id = objectId }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<PermissionEntry>> GetPermissionsAsync(Guid securableObjectId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM PermissionEntries", cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<PermissionEntry>(row, JsonOptions))
            .Where(entry => entry?.SecurableObjectId == securableObjectId).OfType<PermissionEntry>().ToArray();
    }
}
