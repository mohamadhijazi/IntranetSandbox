using System.Security.Cryptography;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Infrastructure.Secrets;

/// <summary>Coordinates credential changes without placing credential material in metadata or audit records.</summary>
public sealed class CredentialRotationService(
    IManagedAccountStore accounts,
    ISecretProvider secrets,
    IEnumerable<IDbCredentialRotator> rotators,
    IDbConnectionFactory connections,
    IContentDatabaseRegistry databaseRegistry,
    IAuditService audit,
    IRequestAuditContext actor,
    ICredentialRotationAuthorizer authorizer,
    IVaultDatabaseLeaseProvider? leases = null) : ICredentialRotationService
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    public async Task RotateAsync(Guid accountId, CancellationToken ct)
    {
        await authorizer.EnsureAuthorizedAsync(ct);
        var gate = Locks.GetOrAdd(accountId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var account = await accounts.GetByIdAsync(accountId, ct)
                ?? throw new KeyNotFoundException("The managed database account was not found.");
            await RecordAsync("CredentialRotationStarted", account, "Started", ct);
            account.Status = ManagedAccountStatus.Rotating;
            await accounts.UpdateAsync(account, ct);
            try
            {
                switch (account.RotationStrategy)
                {
                    case RotationStrategy.VaultDynamicLease:
                    {
                        if (leases is null) throw new InvalidOperationException("Vault database leasing is not configured.");
                        var lease = await leases.CreateLeaseAsync(account, ct);
                        var oldRef = GetActiveSecretRef(account);
                        SetActiveSecretRef(account, lease.SecretRef);
                        account.LastRotatedUtc = DateTimeOffset.UtcNow;
                        account.NextRotationDueUtc = lease.ExpiresUtc;
                        account.Status = ManagedAccountStatus.Active;
                        await accounts.UpdateAsync(account, ct);
                        await connections.RefreshCredentialCacheAsync(account.ContentDatabaseId ?? Guid.Empty, ct);
                        await leases.RevokeLeaseAsync(oldRef, ct);
                        break;
                    }
                    case RotationStrategy.DualSlot:
                    {
                        if (account.AccountScope == AccountScope.ScopedServiceAccount)
                            throw new InvalidOperationException("Dual-slot rotation requires a database login account.");
                        var inactive = account.ActiveSlot == CredentialSlot.SlotA ? CredentialSlot.SlotB : CredentialSlot.SlotA;
                        var password = CreatePassword();
                        var provider = await GetProviderAsync(account, ct);
                        var rotator = rotators.SingleOrDefault(item => item.Provider == provider)
                            ?? throw new InvalidOperationException("No credential rotator is registered for the account provider.");
                        await rotator.SetSlotPasswordAsync(account.AccountName, inactive, password, ct);
                        await secrets.SetSecretAsync(GetSecretRef(account, inactive), password, ct);

                        var previousSlot = account.ActiveSlot;
                        account.ActiveSlot = inactive;
                        account.GraceSlot = previousSlot;
                        account.GracePeriodUntilUtc = DateTimeOffset.UtcNow.AddMinutes(account.GracePeriodMinutes);
                        account.LastRotatedUtc = DateTimeOffset.UtcNow;
                        account.NextRotationDueUtc = DateTimeOffset.UtcNow.AddDays(account.RotationIntervalDays);
                        account.Status = ManagedAccountStatus.GraceCleanupPending;
                        await accounts.UpdateAsync(account, ct);
                        await connections.RefreshCredentialCacheAsync(account.ContentDatabaseId ?? Guid.Empty, ct);
                        break;
                    }
                    case RotationStrategy.EnvelopeKey:
                    {
                        var inactive = account.ActiveSlot == CredentialSlot.SlotA ? CredentialSlot.SlotB : CredentialSlot.SlotA;
                        await secrets.SetSecretAsync(GetSecretRef(account, inactive), CreatePassword(), ct);
                        account.ActiveSlot = inactive;
                        account.LastRotatedUtc = DateTimeOffset.UtcNow;
                        account.NextRotationDueUtc = DateTimeOffset.UtcNow.AddDays(account.RotationIntervalDays);
                        account.Status = ManagedAccountStatus.Active;
                        await accounts.UpdateAsync(account, ct);
                        break;
                    }
                    default:
                        throw new InvalidOperationException("The credential rotation strategy is unsupported.");
                }
                await RecordAsync("CredentialRotated", account, "Succeeded", ct);
            }
            catch
            {
                account.Status = ManagedAccountStatus.Failed;
                await accounts.UpdateAsync(account, CancellationToken.None);
                await RecordAsync("CredentialRotationFailed", account, "Failed", CancellationToken.None);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RevokeExpiredGraceCredentialsAsync(CancellationToken ct)
    {
        await authorizer.EnsureAuthorizedAsync(ct);
        foreach (var account in await accounts.GetExpiredGraceAccountsAsync(DateTimeOffset.UtcNow, ct))
        {
            if (account.GraceSlot is not { } oldSlot) continue;
            try
            {
                var provider = await GetProviderAsync(account, ct);
                var rotator = rotators.SingleOrDefault(item => item.Provider == provider)
                    ?? throw new InvalidOperationException("No credential rotator is registered for the account provider.");
                await rotator.RevokeSlotAsync(account.AccountName, oldSlot, ct);
                await secrets.DeleteSecretAsync(GetSecretRef(account, oldSlot), ct);
                account.GraceSlot = null;
                account.GracePeriodUntilUtc = null;
                account.Status = ManagedAccountStatus.Active;
                await accounts.UpdateAsync(account, ct);
                await RecordAsync("CredentialGraceRevoked", account, "Succeeded", ct);
            }
            catch
            {
                account.Status = ManagedAccountStatus.Failed;
                await accounts.UpdateAsync(account, CancellationToken.None);
                await RecordAsync("CredentialRotationFailed", account, "Failed", CancellationToken.None);
                throw;
            }
        }
    }

    private Task RecordAsync(string action, DatabaseManagedAccount account, string outcome, CancellationToken ct) =>
        audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = actor.ActorId, ActorType = actor.ActorType, Action = action,
            TargetType = "DatabaseManagedAccount", TargetId = account.Id.ToString("D"),
            Scope = account.AccountScope.ToString(), SourceIp = actor.SourceIp,
            CorrelationId = actor.CorrelationId, Outcome = outcome,
            SanitizedDetailsJson = JsonSerializer.Serialize(new { accountId = account.Id, activeSlot = account.ActiveSlot }),
            TimestampUtc = DateTimeOffset.UtcNow
        }, ct);

    private static string CreatePassword()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789-._~!@#$%^&*";
        Span<byte> random = stackalloc byte[48];
        RandomNumberGenerator.Fill(random);
        return string.Create(random.Length, random.ToArray(), (chars, bytes) =>
        {
            for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[bytes[i] % alphabet.Length];
            CryptographicOperations.ZeroMemory(bytes);
        });
    }

    private static string GetSecretRef(DatabaseManagedAccount account, CredentialSlot slot) => slot == CredentialSlot.SlotA ? account.SecretRefSlotA : account.SecretRefSlotB;
    private static string GetActiveSecretRef(DatabaseManagedAccount account) => GetSecretRef(account, account.ActiveSlot);
    private static void SetActiveSecretRef(DatabaseManagedAccount account, string secretRef)
    {
        if (account.ActiveSlot == CredentialSlot.SlotA) account.SecretRefSlotA = secretRef;
        else account.SecretRefSlotB = secretRef;
    }
    private async Task<DatabaseProvider> GetProviderAsync(DatabaseManagedAccount account, CancellationToken ct)
    {
        if (account.ContentDatabaseId is not { } id) return connections.CoreProvider;
        var database = await databaseRegistry.GetByIdAsync(id, ct)
            ?? throw new InvalidOperationException("The managed account content database was not found.");
        return database.Provider;
    }
}
