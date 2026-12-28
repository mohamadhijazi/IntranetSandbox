using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class SubsiteStore(IDbConnectionFactory connections, ISqliteWriteGate gate) : ISubsiteStore
{
    private readonly IdentitySql _sql = new(connections.CoreProvider);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<Subsite>> GetBySiteAsync(Guid siteId, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Subsites WHERE SiteCollectionId = @SiteId",
            new { SiteId = siteId }, cancellationToken: ct));
        return rows.Select(row => JsonSerializer.Deserialize<Subsite>(row, JsonOptions)).OfType<Subsite>().ToArray();
    }
    public Task<Subsite> CreateAsync(Subsite subsite, CancellationToken ct) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? gate.RunAsync(async token => { await SaveAsync(subsite, token); return subsite; }, ct)
        : SaveAsync(subsite, ct);
    private async Task<Subsite> SaveAsync(Subsite subsite, CancellationToken ct)
    {
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var exists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(1) FROM Sites WHERE Id = @SiteId", new { SiteId = subsite.SiteCollectionId }, transaction, cancellationToken: ct));
        if (exists == 0) throw new KeyNotFoundException("Site collection not found.");
        if (subsite.ParentSubsiteId is { } parent)
        {
            var parentExists = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(1) FROM Subsites WHERE Id = @ParentId AND SiteCollectionId = @SiteId",
                new { ParentId = parent, SiteId = subsite.SiteCollectionId }, transaction, cancellationToken: ct));
            if (parentExists == 0) throw new KeyNotFoundException("Parent subsite not found in this site collection.");
        }
        var collision = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Subsites WHERE SiteCollectionId = @SiteId",
            new { SiteId = subsite.SiteCollectionId }, transaction, cancellationToken: ct));
        if (collision.Select(value => JsonSerializer.Deserialize<Subsite>(value, JsonOptions))
            .Any(existing => existing is not null && existing.ParentSubsiteId == subsite.ParentSubsiteId && string.Equals(existing.Slug, subsite.Slug, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A subsite with this slug already exists at that level.");

        var payload = JsonSerializer.Serialize(subsite, JsonOptions);
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO Subsites (Id, SiteCollectionId, ParentSubsiteId, PayloadJson, CreatedUtc) VALUES (@Id, @SiteId, @ParentId, {_sql.Payload}, @CreatedUtc)",
            new { Id = subsite.Id, SiteId = subsite.SiteCollectionId, ParentId = subsite.ParentSubsiteId, PayloadJson = payload, CreatedUtc = DateTimeOffset.UtcNow }, transaction, cancellationToken: ct));
        var parentObjectId = subsite.ParentSubsiteId ?? subsite.SiteCollectionId;
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO SecurableObjects (Id, ObjectType, ParentId, SiteId, HasUniquePermissions) VALUES (@Id, @Type, @ParentId, @SiteId, @HasUniquePermissions)",
            new { Id = subsite.Id, Type = (int)SecurableObjectType.Subsite, ParentId = parentObjectId, SiteId = subsite.SiteCollectionId, HasUniquePermissions = !subsite.InheritPermissions }, transaction, cancellationToken: ct));
        foreach (var kind in new[] { SkillKind.Business, SkillKind.Technical })
        {
            var skill = new SkillDocument
            {
                Id = Guid.NewGuid(), Scope = SkillScope.Subsite, SiteId = subsite.SiteCollectionId, SubsiteId = subsite.Id,
                Kind = kind, FileName = $"subsite-{kind.ToString().ToLowerInvariant()}.md",
                DraftMarkdown = $"# {subsite.Title}\nUse published content within this subsite and respect inherited permissions."
            };
            await connection.ExecuteAsync(new CommandDefinition(
                $"INSERT INTO SkillFiles (Id, PayloadJson, CreatedUtc) VALUES (@Id, {_sql.Payload}, @CreatedUtc)",
                new { skill.Id, PayloadJson = JsonSerializer.Serialize(skill, JsonOptions), CreatedUtc = DateTimeOffset.UtcNow },
                transaction, cancellationToken: ct));
        }
        await transaction.CommitAsync(ct);
        return subsite;
    }
}
