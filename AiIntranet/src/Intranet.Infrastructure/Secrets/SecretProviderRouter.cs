using Intranet.Application.Abstractions;
using Microsoft.Extensions.Options;

namespace Intranet.Infrastructure.Secrets;

public sealed class SecretProviderRouter(
    IOptions<VaultOptions> options,
    HashiCorpVaultSecretProvider vaultProvider,
    DatabaseEnvelopeSecretProvider databaseProvider) : ISecretProvider
{
    private ISecretProvider Default => options.Value.Enabled ? vaultProvider : databaseProvider;

    private ISecretProvider Resolve(string reference) => reference.StartsWith("admin/", StringComparison.Ordinal) ? databaseProvider : Default;

    public Task<string> GetSecretAsync(string secretRef, CancellationToken ct) => Resolve(secretRef).GetSecretAsync(secretRef, ct);

    public Task SetSecretAsync(string secretRef, string secret, CancellationToken ct) => Resolve(secretRef).SetSecretAsync(secretRef, secret, ct);

    public Task DeleteSecretAsync(string secretRef, CancellationToken ct) => Resolve(secretRef).DeleteSecretAsync(secretRef, ct);

    public Task<string> GetMaskedPreviewAsync(string secretRef, CancellationToken ct) => Resolve(secretRef).GetMaskedPreviewAsync(secretRef, ct);
}
