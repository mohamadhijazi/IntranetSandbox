using Intranet.Application.Abstractions;

namespace Intranet.Web.Security;

public sealed class HttpRequestAuditContext(IHttpContextAccessor contextAccessor) : IRequestAuditContext
{
    private HttpContext? Context => contextAccessor.HttpContext;

    public string CorrelationId => Context?.TraceIdentifier ?? "system";

    public string? ActorId => Context?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    public string ActorType => Context?.User.Identity?.IsAuthenticated == true ? "User" : "Service";

    public string? SourceIp => Context?.Connection.RemoteIpAddress?.ToString();
}
