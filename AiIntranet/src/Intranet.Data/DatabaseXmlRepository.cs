using System.Xml.Linq;
using System.Data;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Intranet.Data;

public sealed class DatabaseXmlRepository(IDbConnectionFactory connectionFactory, ISqliteWriteGate sqliteWriteGate) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var connection = connectionFactory.CreateCoreConnectionAsync(CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        const string sql = "SELECT XmlPayload FROM DataProtectionKeys ORDER BY CreatedUtc, Id";
        var payloads = connection.Query<string>(new CommandDefinition(sql, commandTimeout: 30)).ToArray();
        return payloads.Select(XElement.Parse).ToArray();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        if (connectionFactory.CoreProvider == DatabaseProvider.Sqlite)
        {
            sqliteWriteGate.RunAsync(
                async ct => { await StoreElementCoreAsync(element, friendlyName, ct); return true; },
                CancellationToken.None).GetAwaiter().GetResult();
        }
        else
        {
            StoreElementCoreAsync(element, friendlyName, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    private async Task StoreElementCoreAsync(XElement element, string friendlyName, CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        const string sql = """
            INSERT INTO DataProtectionKeys (Id, FriendlyName, XmlPayload, CreatedUtc)
            VALUES (@Id, @FriendlyName, @XmlPayload, @CreatedUtc)
            """;
        var parameters = new DynamicParameters();
        parameters.Add("Id", Guid.NewGuid(), DbType.Guid);
        parameters.Add("FriendlyName", friendlyName, DbType.String);
        parameters.Add("XmlPayload", element.ToString(SaveOptions.DisableFormatting), DbType.String);
        parameters.Add("CreatedUtc", DateTimeOffset.UtcNow, DbType.DateTimeOffset);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, commandTimeout: 30, cancellationToken: ct));
    }
}
