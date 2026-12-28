using Intranet.Web.Middleware;

namespace Intranet.Web.Explorer;

public sealed class ExplorerMiddleware(RequestDelegate next, ILogger<ExplorerMiddleware> logger)
{
    public static bool Matches(HttpContext context)
    {
        var request = context.Request;
        // WebClient normally consumes DavWWWRoot before making the HTTP request.
        return request.Path.StartsWithSegments("/explorer") || request.Path.StartsWithSegments("/DavWWWRoot") ||
            (request.Path.StartsWithSegments("/webdav") || request.Path == "/" && request.Method is "OPTIONS" or "PROPFIND") &&
            request.Headers.UserAgent.ToString().StartsWith("Microsoft-WebDAV-MiniRedir/", StringComparison.OrdinalIgnoreCase);
    }

    public Task InvokeAsync(HttpContext context, SiteScope scope)
    {
        var request = context.Request;
        if (HttpMethods.IsPut(request.Method) || request.Method.Equals("COPY", StringComparison.OrdinalIgnoreCase) ||
            request.Method.Equals("MOVE", StringComparison.OrdinalIgnoreCase))
            request.EnableBuffering();
        // Preserve the public mount in hrefs and MOVE/COPY destinations. Never rewrite the HTTP path.
        var path = request.Path;
        path.StartsWithSegments("/DavWWWRoot", out var alias, out var rest);
        if (!alias.HasValue) rest = path;
        if (!rest.StartsWithSegments("/webdav", out var mount, out _) &&
            !rest.StartsWithSegments("/explorer", out mount, out _))
            mount = PathString.Empty;
        scope.FileRoot = path == "/" ? "/explorer" : alias.Add(mount);

        context.Response.OnStarting(() =>
        {
            logger.LogInformation("Explorer {Method} on {Mount} returned {StatusCode} ({Scheme}), correlation {CorrelationId}",
                request.Method, scope.FileRoot.HasValue ? scope.FileRoot.Value : "/", context.Response.StatusCode,
                context.User.Identity?.AuthenticationType ?? "anonymous", context.TraceIdentifier);
            return Task.CompletedTask;
        });
        return next(context);
    }
}
