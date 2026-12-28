using Intranet.Application.Abstractions;

namespace Intranet.Web.Security;

public sealed class HttpCredentialRotationAuthorizer(IHttpContextAccessor accessor) : ICredentialRotationAuthorizer
{
    public Task EnsureAuthorizedAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var context = accessor.HttpContext;
        if (context is not null && !context.User.IsInRole("GlobalAdmin") &&
            context.User.FindFirst("internal_scheduler")?.Value != "true")
            throw new UnauthorizedAccessException("Credential rotation requires GlobalAdmin or the internal scheduler identity.");
        return Task.CompletedTask;
    }
}
