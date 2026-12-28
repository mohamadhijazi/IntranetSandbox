using System.Data;
using System.Data.Common;
using System.IO.Compression;
using System.Text.Json;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;

namespace Intranet.Infrastructure.Backups;

/// <summary>Exports a transactionally consistent snapshot per database into a portable archive.</summary>
public sealed class DatabaseBackupService(IDbConnectionFactory connections, IContentDatabaseRegistry databases) : IBackupService
{
    private static readonly string[] Tables =
    [
        "Users", "Roles", "Groups", "UserGroups", "ContentDatabases", "DatabaseManagedAccounts", "Sites", "Subsites",
        "AlternateAccessMappings", "PermissionEntries", "SecurableObjects", "CrossSiteGrants", "Templates", "SkillFiles",
        "CustomApps", "Translations", "Connectors", "ContentWebhookSubscriptions", "ContentWebhookDeliveries", "WebhookOutbox",
        "MailQueue", "InboundMailItems", "ScheduledJobs", "JobLocks", "AuditLogs", "ErrorRecords", "DataProtectionKeys",
        "Quotas", "RetentionPolicies", "FileChunks", "OutboxMessages", "Lists", "ListFieldDefinitions", "ListViews", "ListItems", "ListItemVersions", "Libraries", "LibraryItems", "LibraryFileVersions", "MediaCaptions", "VideoPlaybackProgress", "LibraryLocks", "UploadQuarantineChunks",
        "CmsPages", "LibraryFolders", "AuthProviders", "AdminSettings", "AiQuotas", "AiUsageRecords", "PersonalAccessTokens",
        "SearchDocuments", "VaultFallbackSecrets", "__SchemaMigrations"
    ];

    public async Task<Stream> CreateSnapshotAsync(CancellationToken ct)
    {
        var active = await databases.GetAllAsync(ct);
        var opened = new List<(string Name, DbConnection Connection, DbTransaction Transaction)>();
        try
        {
            var core = await connections.CreateCoreConnectionAsync(ct);
            var coreTransaction = await core.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            opened.Add(("core", core, coreTransaction));
            foreach (var database in active.Where(database => !database.IsDefault))
            {
                var connection = await connections.CreateContentConnectionAsync(database, ct);
                var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                opened.Add((database.Name, connection, transaction));
            }

            var archiveStream = new MemoryStream();
            using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var snapshot in opened)
                {
                    var safeName = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(snapshot.Name))).ToLowerInvariant()[..16];
                    await WriteEntryAsync(archive, $"databases/{safeName}/snapshot.json", snapshot.Connection, snapshot.Transaction, snapshot.Name, ct);
                }
                await WriteEntryAsync(archive, "manifest.json", JsonSerializer.Serialize(new
                {
                    SchemaVersion = 2,
                    CreatedUtc = DateTimeOffset.UtcNow,
                    Databases = opened.Select(item => item.Name).ToArray(),
                    Tables
                }), ct);
            }
            foreach (var (_, _, transaction) in opened) await transaction.CommitAsync(ct);
            archiveStream.Position = 0;
            return archiveStream;
        }
        catch
        {
            foreach (var (_, _, transaction) in opened)
            {
                try { await transaction.RollbackAsync(CancellationToken.None); } catch { }
            }
            throw;
        }
        finally
        {
            foreach (var (_, connection, transaction) in opened)
            {
                await transaction.DisposeAsync();
                await connection.DisposeAsync();
            }
        }
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string path, DbConnection connection,
        DbTransaction transaction, string databaseName, CancellationToken ct)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteString("database", databaseName);
        writer.WriteStartObject("tables");
        var discovery = connection.GetType().Name switch
        {
            "SqliteConnection" => "SELECT name FROM sqlite_master WHERE type = 'table'",
            "MySqlConnection" => "SELECT table_name FROM information_schema.tables WHERE table_schema = DATABASE()",
            "NpgsqlConnection" => "SELECT tablename FROM pg_tables WHERE schemaname = current_schema()",
            "SqlConnection" => "SELECT name FROM sys.tables WHERE schema_id = SCHEMA_ID()",
            _ => throw new NotSupportedException("Unsupported snapshot database.")
        };
        var names = await connection.QueryAsync<string>(new CommandDefinition(discovery, transaction: transaction, cancellationToken: ct));
        foreach (var name in names)
        {
            var table = Tables.FirstOrDefault(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
            if (table is null && !System.Text.RegularExpressions.Regex.IsMatch(name, @"\Alist_[a-f0-9]{32}\z")) continue;
            var quoted = connection.GetType().Name switch
            {
                "MySqlConnection" => $"`{name}`",
                "SqlConnection" => $"[{name}]",
                _ => $"\"{name}\""
            };
            writer.WriteStartArray(table ?? name);
            var rows = await connection.QueryAsync(new CommandDefinition($"SELECT * FROM {quoted}", transaction: transaction, cancellationToken: ct));
            foreach (var row in rows)
                JsonSerializer.Serialize(writer, (IDictionary<string,object>)row);
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
        await writer.FlushAsync(ct);
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string path, string content, CancellationToken ct)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(content.AsMemory(), ct);
    }
}
