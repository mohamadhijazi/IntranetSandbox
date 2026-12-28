namespace Intranet.Application.Abstractions;

public interface ICredentialRotationAuthorizer
{
    Task EnsureAuthorizedAsync(CancellationToken ct);
}
