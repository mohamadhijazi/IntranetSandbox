namespace Intranet.Application.Abstractions;

public interface ICredentialRotationService
{
    Task RotateAsync(Guid accountId, CancellationToken ct);

    Task RevokeExpiredGraceCredentialsAsync(CancellationToken ct);
}
