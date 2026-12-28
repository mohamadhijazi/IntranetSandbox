using System.Data;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Enums;

namespace Intranet.Infrastructure.Secrets;

public sealed class DatabaseEnvelopeSecretProvider(
    IDbConnectionFactory connectionFactory,
    ISqliteWriteGate sqliteWriteGate,
    ISecretAuditSink auditSink) : ISecretProvider
{
    private const int TagSizeBytes = 16;
    private const int NonceSizeBytes = 12;

    public async Task<string> GetSecretAsync(string secretRef, CancellationToken ct)
    {
        ValidateSecretRef(secretRef);
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        var parameters = new DynamicParameters();
        parameters.Add("SecretRef", secretRef, DbType.String);
        var record = await connection.QuerySingleOrDefaultAsync<EncryptedSecret>(new CommandDefinition(
            "SELECT Nonce, Ciphertext, AuthenticationTag FROM VaultFallbackSecrets WHERE SecretRef = @SecretRef",
            parameters,
            commandTimeout: 30,
            cancellationToken: ct));
        if (record is null)
        {
            throw new SecretProviderException();
        }

        var key = EnvelopeMasterKey.Load();
        var plaintext = new byte[record.Ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagSizeBytes);
            aes.Decrypt(record.Nonce, record.Ciphertext, record.AuthenticationTag, plaintext, Encoding.UTF8.GetBytes(secretRef));
            var secret = Encoding.UTF8.GetString(plaintext);
            await auditSink.RecordSecretEventAsync("SecretRead", secretRef, ct);
            return secret;
        }
        catch (CryptographicException)
        {
            throw new SecretProviderException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public async Task SetSecretAsync(string secretRef, string secret, CancellationToken ct)
    {
        ValidateSecretRef(secretRef);
        ArgumentNullException.ThrowIfNull(secret);
        var key = EnvelopeMasterKey.Load();
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];
        try
        {
            using var aes = new AesGcm(key, TagSizeBytes);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Encoding.UTF8.GetBytes(secretRef));
            if (connectionFactory.CoreProvider == DatabaseProvider.Sqlite)
            {
                await sqliteWriteGate.RunAsync(async gateToken =>
                {
                    await StoreEncryptedAsync(secretRef, nonce, ciphertext, tag, gateToken);
                    return true;
                }, ct);
            }
            else
            {
                await StoreEncryptedAsync(secretRef, nonce, ciphertext, tag, ct);
            }

            await auditSink.RecordSecretEventAsync("SecretWritten", secretRef, ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public async Task DeleteSecretAsync(string secretRef, CancellationToken ct)
    {
        ValidateSecretRef(secretRef);
        async Task<bool> DeleteAsync(CancellationToken token)
        {
            await using var connection = await connectionFactory.CreateCoreConnectionAsync(token);
            var parameters = new DynamicParameters();
            parameters.Add("SecretRef", secretRef, DbType.String);
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM VaultFallbackSecrets WHERE SecretRef = @SecretRef",
                parameters,
                commandTimeout: 30,
                cancellationToken: token));
            return true;
        }

        if (connectionFactory.CoreProvider == DatabaseProvider.Sqlite)
        {
            await sqliteWriteGate.RunAsync(DeleteAsync, ct);
        }
        else
        {
            await DeleteAsync(ct);
        }

        await auditSink.RecordSecretEventAsync("SecretDeleted", secretRef, ct);
    }

    public async Task<string> GetMaskedPreviewAsync(string secretRef, CancellationToken ct)
    {
        var secret = await GetSecretAsync(secretRef, ct);
        return secret.Length <= 8 ? "********" : $"{secret[..3]}…{secret[^4..]}";
    }

    private async Task StoreEncryptedAsync(string secretRef, byte[] nonce, byte[] ciphertext, byte[] tag, CancellationToken ct)
    {
        await using var connection = await connectionFactory.CreateCoreConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var deleteParameters = new DynamicParameters();
        deleteParameters.Add("SecretRef", secretRef, DbType.String);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM VaultFallbackSecrets WHERE SecretRef = @SecretRef",
            deleteParameters,
            transaction,
            commandTimeout: 30,
            cancellationToken: ct));

        var insertParameters = new DynamicParameters();
        insertParameters.Add("Id", Guid.NewGuid(), DbType.Guid);
        insertParameters.Add("SecretRef", secretRef, DbType.String);
        insertParameters.Add("Nonce", nonce, DbType.Binary);
        insertParameters.Add("Ciphertext", ciphertext, DbType.Binary);
        insertParameters.Add("AuthenticationTag", tag, DbType.Binary);
        insertParameters.Add("KeyVersion", 1, DbType.Int32);
        insertParameters.Add("CreatedUtc", DateTimeOffset.UtcNow, DbType.DateTimeOffset);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO VaultFallbackSecrets (Id, SecretRef, Nonce, Ciphertext, AuthenticationTag, KeyVersion, CreatedUtc)
            VALUES (@Id, @SecretRef, @Nonce, @Ciphertext, @AuthenticationTag, @KeyVersion, @CreatedUtc)
            """,
            insertParameters,
            transaction,
            commandTimeout: 30,
            cancellationToken: ct));
        await transaction.CommitAsync(ct);
    }

    private static void ValidateSecretRef(string secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef) || secretRef.Length > 512)
        {
            throw new ArgumentException("Secret reference is invalid.", nameof(secretRef));
        }
    }

    private sealed class EncryptedSecret
    {
        public byte[] Nonce { get; init; } = [];
        public byte[] Ciphertext { get; init; } = [];
        public byte[] AuthenticationTag { get; init; } = [];
    }
}
