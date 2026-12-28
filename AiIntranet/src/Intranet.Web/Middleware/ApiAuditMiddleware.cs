using Intranet.Application.Abstractions;
using Intranet.Domain.Entities;
using System.Security.Claims;
using System.Text.Json;

namespace Intranet.Web.Middleware;

/// <summary>Records API request metadata without buffering or recording request bodies.</summary>
public sealed class ApiAuditMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAuditService audit)
    {
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        try
        {
            await next(context);
        }
        finally
        {
            var actorId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var status = context.Response.StatusCode;
            try
            {
                await audit.RecordAsync(new AuditEntry
                {
                    Id = Guid.NewGuid(), ActorId = actorId,
                    ActorType = actorId is null ? "Anonymous" : "User",
                    Action = context.Request.Method,
                    TargetType = "ApiRequest",
                    TargetId = path.Value,
                    Scope = "Api",
                    SourceIp = context.Connection.RemoteIpAddress?.ToString(),
                    CorrelationId = context.TraceIdentifier,
                    Outcome = status < 400 ? "Succeeded" : "Failed",
                    SanitizedDetailsJson = JsonSerializer.Serialize(new
                    {
                        route = context.GetEndpoint()?.DisplayName,
                        status,
                        queryKeys = context.Request.Query.Keys.Select(key => key.Length <= 64 ? key : key[..64]).ToArray()
                    }),
                    TimestampUtc = DateTimeOffset.UtcNow
                }, context.RequestAborted);
            }
            catch
            {
                // Core database not configured yet — skip audit recording until setup completes.
            }
        }
    }
}
