using Intranet.Domain.Enums;

namespace Intranet.Application.Abstractions;

public interface IDbCredentialRotator
{
    DatabaseProvider Provider { get; }

    Task SetSlotPasswordAsync(string accountName, CredentialSlot slot, string password, CancellationToken ct);

    Task RevokeSlotAsync(string accountName, CredentialSlot slot, CancellationToken ct);
}
