namespace Intranet.Application.Abstractions;

public interface ISecretProvider
{
    Task<string> GetSecretAsync(string secretRef, CancellationToken ct);

    Task SetSecretAsync(string secretRef, string secret, CancellationToken ct);

    Task DeleteSecretAsync(string secretRef, CancellationToken ct);

    Task<string> GetMaskedPreviewAsync(string secretRef, CancellationToken ct);
}
