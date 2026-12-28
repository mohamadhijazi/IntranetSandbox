using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Data;

public sealed class DapperAuditService(IDbConnectionFactory connections, ISqliteWriteGate writeGate) : IAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task RecordAsync(AuditEntry entry, CancellationToken ct) => connections.CoreProvider == DatabaseProvider.Sqlite
        ? writeGate.RunAsync(async token => { await WriteAsync(entry, token); return true; }, ct)
        : WriteAsync(entry, ct);

    private async Task WriteAsync(AuditEntry entry, CancellationToken ct)
    {
        var details = Sanitize(entry.SanitizedDetailsJson);
        await using var connection = await connections.CreateCoreConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            $"INSERT INTO AuditLogs (Id, PayloadJson, CreatedUtc) VALUES {new IdentitySql(connections.CoreProvider).Values}",
            new { Id = entry.Id.ToString("D"), PayloadJson = JsonSerializer.Serialize(new { entry.ActorId, entry.ActorType, entry.Action,
                entry.TargetType, entry.TargetId, entry.SiteId, entry.Scope, entry.SourceIp, entry.CorrelationId,
                entry.Outcome, SanitizedDetailsJson = details, entry.TimestampUtc }, JsonOptions), CreatedUtc = entry.TimestampUtc },
            cancellationToken: ct));
    }

    private static string Sanitize(string input)
    {
        try
        {
            using var document = JsonDocument.Parse(input);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream)) WriteElement(writer, document.RootElement);
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return "{}";
        }
    }

    private static void WriteElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    if (Regex.IsMatch(property.Name, "secret|password|token|credential|private.?key", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        writer.WriteStringValue("[REDACTED]");
                    else WriteElement(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteElement(writer, item);
                writer.WriteEndArray();
                break;
            default: element.WriteTo(writer); break;
        }
    }
}
