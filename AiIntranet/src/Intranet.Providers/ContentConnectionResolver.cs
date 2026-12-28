using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Providers;

public sealed class ContentConnectionResolver(ISecretProvider secrets, IDatabaseConfigurationService database)
    : IContentDatabaseConnectionStringResolver
{
    public async Task<string> ResolveAsync(ContentDatabase contentDatabase, CancellationToken ct)
    {
        var value = await secrets.GetSecretAsync(contentDatabase.EncryptedConnectionStringRef, ct);
        if (contentDatabase.Provider != DatabaseProvider.Sqlite) return value;
        var settings = DatabaseSetup.Prepare("Sqlite", value, database.DataDirectory);
        return DatabaseSetup.ForRuntime(settings).ConnectionString;
    }

    public Task<string> RefreshAsync(ContentDatabase contentDatabase, CancellationToken ct) => ResolveAsync(contentDatabase, ct);
}
