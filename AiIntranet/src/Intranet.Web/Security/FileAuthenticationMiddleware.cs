using System.Security.Claims;
using Intranet.Web.Middleware;
using Microsoft.AspNetCore.Authentication;

namespace Intranet.Web.Security;

public sealed class FileAuthenticationMiddleware(RequestDelegate next, string basicScheme, ILogger<FileAuthenticationMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, SiteScope scope)
    {
        var request = context.Request;
        var scheme = request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? "PersonalAccessToken" : basicScheme;
        var result = await context.AuthenticateAsync(scheme);
        if (!result.Succeeded || !Guid.TryParse(result.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
        {
            await context.ChallengeAsync(basicScheme);
            return;
        }

        context.User = result.Principal;
        scope.Actor = actor;
        var scopes = context.User.FindFirstValue("scope")?.Split(' ') ?? [];
        var read = request.Method is "PROPFIND" or "GET" or "HEAD";
        if (!scopes.Contains("WebDAV:ReadWrite") && (!read || !scopes.Contains("WebDAV:Read")))
        {
            logger.LogInformation("File access denied by scope for {Method}, correlation {CorrelationId}",
                request.Method, context.TraceIdentifier);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }
}
