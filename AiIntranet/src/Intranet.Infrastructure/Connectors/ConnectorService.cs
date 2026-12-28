using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using Intranet.Domain.Enums;

namespace Intranet.Infrastructure.Connectors;

public sealed class ConnectorService(IDbConnectionFactory connections, ISqliteWriteGate gate,
    IHttpClientFactory clients, ISecretProvider secrets, IPermissionEvaluator permissions,
    ISecurityGroupStore groups, IAuditService audit) : IConnectorService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Regex Key = new(@"\A[A-Za-z][A-Za-z0-9_-]{0,62}\z", RegexOptions.CultureInvariant);
    private static readonly Regex QueryKey = new(@"\A[$@]?[A-Za-z][A-Za-z0-9_.-]{0,62}\z", RegexOptions.CultureInvariant);

    public async Task<ConnectorDefinition?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        var payload = await db.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT PayloadJson FROM Connectors WHERE Id = @id", new { id }, cancellationToken: ct));
        return payload is null ? null : JsonSerializer.Deserialize<ConnectorDefinition>(payload, Json);
    }

    public async Task<ConnectorDefinition[]> ListAsync(Guid siteId, CancellationToken ct)
    {
        await using var db = await connections.CreateCoreConnectionAsync(ct);
        var payloads = await db.QueryAsync<string>(new CommandDefinition("SELECT PayloadJson FROM Connectors", cancellationToken: ct));
        return payloads.Select(p => JsonSerializer.Deserialize<ConnectorDefinition>(p, Json)).OfType<ConnectorDefinition>()
            .Where(p => p.SiteId == siteId).ToArray();
    }

    public async Task SaveAsync(ConnectorDefinition definition, CancellationToken ct)
    {
        async Task Persist(ConnectorDefinition value, CancellationToken token)
        {
            await using var db = await connections.CreateCoreConnectionAsync(token);
            var payload = JsonSerializer.Serialize(value, Json);
            var json = db.GetType().Name == "NpgsqlConnection" ? "CAST(@payload AS jsonb)" : "@payload";
            var changed = await db.ExecuteAsync(new CommandDefinition($"UPDATE Connectors SET PayloadJson = {json} WHERE Id = @id",
                new { value.Id, payload }, cancellationToken: token));
            if (changed == 0)
                await db.ExecuteAsync(new CommandDefinition($"INSERT INTO Connectors (Id, PayloadJson, CreatedUtc) VALUES (@Id, {json}, @CreatedUtc)",
                    new { value.Id, payload, value.CreatedUtc }, cancellationToken: token));
        }
        if (connections.CoreProvider == DatabaseProvider.Sqlite)
            await gate.RunAsync(async token => { await Persist(definition, token); return true; }, ct);
        else await Persist(definition, ct);
    }

    public async Task<JsonElement> ExecuteAsync(Guid id, string operation, JsonElement input, Guid siteId,
        Guid? subsiteId, Guid userId, CancellationToken ct)
    {
        var connector = await GetAsync(id, ct);
        if (connector is null || connector.SiteId != siteId || connector.SubsiteId != subsiteId || !connector.Enabled)
            throw new KeyNotFoundException("Enabled connector not found at this site.");
        if (!await permissions.AuthorizeAsync(userId, subsiteId ?? siteId, PermissionMask.ViewPublished, ct))
            throw new UnauthorizedAccessException("The site is unavailable.");
        if (connector.AllowedGroupIds.Length > 0 &&
            !(await groups.GetUserGroupIdsAsync(userId, ct)).Intersect(connector.AllowedGroupIds).Any())
            throw new UnauthorizedAccessException("Connector access is restricted.");
        var selected = connector.Operations.SingleOrDefault(o => o.Name == operation)
            ?? throw new KeyNotFoundException("Connector operation not found.");
        if (input.ValueKind != JsonValueKind.Object || input.GetRawText().Length > 65536)
            throw new ArgumentException("Connector input must be a bounded JSON object.");
        var target = new Uri(new Uri(connector.BaseUrl.TrimEnd('/') + "/"), selected.Path.TrimStart('/'));
        var query = new List<string>();
        foreach (var (name, field) in selected.QueryFields ?? [])
            if (input.TryGetProperty(field, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                query.Add(Uri.EscapeDataString(name) + "=" + Uri.EscapeDataString(value.ToString()));
        if (query.Count > 0) target = new Uri(target + (target.Query.Length == 0 ? "?" : "&") + string.Join("&", query));
        var mapped = new JsonObject();
        foreach (var (name, field) in selected.RequestFields ?? [])
            if (input.TryGetProperty(field, out var value)) Insert(mapped, name, value);
        string? secret = null;
        if (connector.Authentication != "None")
            secret = await secrets.GetSecretAsync(connector.SecretRef!, ct);
        if (connector.Authentication == "OAuth2ClientCredentials")
            secret = await FetchTokenAsync(connector, secret!, ct);
        HttpRequestMessage MakeRequest()
        {
            var request = new HttpRequestMessage(new HttpMethod(selected.Method), target);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (selected.Method != "GET")
                request.Content = new StringContent(JsonSerializer.Serialize(mapped), Encoding.UTF8, "application/json");
            switch (connector.Authentication)
            {
                case "Bearer" or "OAuth2ClientCredentials": request.Headers.Authorization = new("Bearer", secret); break;
                case "Basic": request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(connector.UserName + ":" + secret))); break;
                case "ApiKey": request.Headers.TryAddWithoutValidation(connector.HeaderName!, secret); break;
            }
            return request;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        async Task Record(string outcome) => await audit.RecordAsync(new AuditEntry
        {
            Id = Guid.NewGuid(), ActorId = userId.ToString("D"), ActorType = "User", Action = "ConnectorInvoked",
            TargetType = "Connector", TargetId = id.ToString("D"), SiteId = siteId, Scope = "Connector",
            CorrelationId = Guid.NewGuid().ToString("N"), Outcome = outcome,
            SanitizedDetailsJson = JsonSerializer.Serialize(new { operation }), TimestampUtc = DateTimeOffset.UtcNow
        }, ct);
        try
        {
        HttpResponseMessage response;
        for (var attempt = 0; ; attempt++)
        {
            using var request = MakeRequest();
            response = await clients.CreateClient("SafeOutbound").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (selected.Method != "GET" || attempt >= 2 ||
                response.StatusCode is not (System.Net.HttpStatusCode.TooManyRequests or
                    System.Net.HttpStatusCode.BadGateway or System.Net.HttpStatusCode.ServiceUnavailable or
                    System.Net.HttpStatusCode.GatewayTimeout)) break;
            response.Dispose();
            await Task.Delay(TimeSpan.FromMilliseconds(200 * (1 << attempt)), timeout.Token);
        }
        using (response)
        {
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("The connector request failed.");
        if (response.Content.Headers.ContentLength is > 2_097_152) throw new InvalidOperationException("Connector response is too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        await using var bounded = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if (bounded.Length + count > 2_097_152) throw new InvalidOperationException("Connector response is too large.");
            bounded.Write(buffer, 0, count);
        }
        bounded.Position = 0;
        using var content = await JsonDocument.ParseAsync(bounded, new JsonDocumentOptions { MaxDepth = 32 }, timeout.Token);
        var source = Select(content.RootElement, selected.ResponsePath);
        JsonElement result = source.Clone();
        if (selected.ResponseFields is { Count: > 0 } fields)
        {
            var output = new JsonObject();
            foreach (var (name, path) in fields) Insert(output, name, Select(source, path));
            result = JsonSerializer.SerializeToElement(output);
        }
        await Record("Succeeded");
        return result;
        }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            try { await Record("Failed"); } catch { /* Preserve the connector failure. */ }
            if (ex is JsonException) throw new HttpRequestException("Connector response was invalid.");
            if (ex is HttpRequestException or TaskCanceledException) throw new HttpRequestException("Connector request failed or timed out.");
            throw;
        }
    }

    public static JsonElement Select(JsonElement source, string? path)
    {
        if (string.IsNullOrEmpty(path)) return source.Clone();
        if (!path.StartsWith('/') || path.Length > 256) throw new ArgumentException("Use a JSON pointer for response mapping.");
        foreach (var piece in path.Split('/').Skip(1))
        {
            var key = piece.Replace("~1", "/").Replace("~0", "~");
            if (source.ValueKind == JsonValueKind.Object && source.TryGetProperty(key, out var child)) source = child;
            else if (source.ValueKind == JsonValueKind.Array && int.TryParse(key, out var index) && index >= 0 && index < source.GetArrayLength()) source = source[index];
            else return JsonSerializer.SerializeToElement<object?>(null);
        }
        return source.Clone();
    }

    private static void Insert(JsonObject output, string target, JsonElement value)
    {
        var pieces = target.StartsWith('/') ? target.Split('/').Skip(1) : [target];
        var parts = pieces.Select(p => p.Replace("~1", "/").Replace("~0", "~")).ToArray();
        var cursor = output;
        foreach (var part in parts[..^1])
        {
            if (cursor[part] is null) cursor[part] = new JsonObject();
            cursor = cursor[part] as JsonObject ?? throw new ArgumentException("Mapping paths overlap.");
        }
        cursor[parts[^1]] = JsonNode.Parse(value.GetRawText());
    }

    private static bool ValidTarget(string? value)
    {
        if (value is null) return false;
        if (Key.IsMatch(value)) return true;
        if (!value.StartsWith('/') || value.Length > 256) return false;
        var pieces = value.Split('/').Skip(1).ToArray();
        return pieces.Length is > 0 and <= 12 && pieces.All(p =>
            p.Length is > 0 and <= 63 && Regex.IsMatch(p, @"\A[A-Za-z0-9_.@-]+\z", RegexOptions.CultureInvariant));
    }

    private async Task<string> FetchTokenAsync(ConnectorDefinition connector, string clientSecret, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, connector.TokenUrl);
            var fields = new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials", ["client_id"] = connector.ClientId!,
                ["client_secret"] = clientSecret
            };
            if (!string.IsNullOrWhiteSpace(connector.Scopes)) fields["scope"] = connector.Scopes;
            request.Content = new FormUrlEncodedContent(fields);
            using var response = await clients.CreateClient("SafeOutbound")
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException();
            await response.Content.LoadIntoBufferAsync(65_536, timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var json = await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 8 }, timeout.Token);
            if (!json.RootElement.TryGetProperty("access_token", out var token) ||
                token.ValueKind != JsonValueKind.String || token.GetString() is not { Length: > 0 and <= 8192 } value)
                throw new JsonException();
            return value;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
        {
            throw new HttpRequestException("Connector authentication failed or timed out.");
        }
    }

    public static void Validate(ConnectorDefinition item)
    {
        if (!Key.IsMatch(item.Slug) || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 120 ||
            item.Kind is not ("REST" or "OData" or "GraphQL") ||
            item.Authentication is not ("None" or "Bearer" or "Basic" or "ApiKey" or "OAuth2ClientCredentials") ||
            !Uri.TryCreate(item.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            item.Operations.Length is < 1 or > 32 || item.Operations.Any(o => o is null) ||
            item.Operations.Select(o => o.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != item.Operations.Length ||
            item.AllowedGroupIds.Length > 64)
            throw new ArgumentException("Connector configuration is invalid.");
        if (item.Authentication == "Basic" && string.IsNullOrWhiteSpace(item.UserName) ||
            item.Authentication == "ApiKey" && (item.HeaderName is null || !Key.IsMatch(item.HeaderName)) ||
            item.Authentication == "ApiKey" && item.HeaderName is not null &&
                new[] { "Host", "Authorization", "Cookie", "Content-Length", "Transfer-Encoding", "Proxy-Authorization" }
                    .Contains(item.HeaderName, StringComparer.OrdinalIgnoreCase) ||
            item.Authentication == "OAuth2ClientCredentials" &&
                (!Uri.TryCreate(item.TokenUrl, UriKind.Absolute, out var tokenUri) || tokenUri.Scheme != "https" ||
                 tokenUri.UserInfo.Length != 0 || tokenUri.Fragment.Length != 0 ||
                 string.IsNullOrWhiteSpace(item.ClientId) || item.ClientId.Length > 256 ||
                 item.ClientId.Any(char.IsControl) || item.Scopes?.Length > 1024 ||
                 item.Scopes?.Any(char.IsControl) == true) ||
            item.Authentication != "None" && string.IsNullOrWhiteSpace(item.SecretRef))
            throw new ArgumentException("Connector authentication is incomplete.");
        foreach (var operation in item.Operations)
        {
            if (operation is null || operation.Name is null || !Key.IsMatch(operation.Name) ||
                operation.Method is not ("GET" or "POST" or "PUT" or "PATCH") ||
                operation.Path is null || operation.Path.Length > 512 || !operation.Path.StartsWith('/') || operation.Path.StartsWith("//") ||
                operation.Path.Contains("..") || operation.Path.Contains('?') || operation.Path.Contains('#') ||
                operation.Path.Contains('\\') || operation.Path.Contains('{') ||
                (operation.RequestFields ?? []).Any(p => !ValidTarget(p.Key) || p.Value is null || !Key.IsMatch(p.Value)) ||
                (operation.QueryFields ?? []).Any(p => !QueryKey.IsMatch(p.Key) || p.Value is null || !Key.IsMatch(p.Value)) ||
                (operation.ResponseFields ?? []).Any(p => !ValidTarget(p.Key) || p.Value is null || !p.Value.StartsWith('/') || p.Value.Length > 256) ||
                operation.ResponsePath is { Length: > 0 } path && (!path.StartsWith('/') || path.Length > 256))
                throw new ArgumentException("Connector operation mapping is invalid.");
        }
    }
}
