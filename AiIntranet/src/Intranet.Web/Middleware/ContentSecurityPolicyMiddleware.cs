namespace Intranet.Web.Middleware;

public sealed class ContentSecurityPolicyMiddleware(RequestDelegate next)
{
    private const string Policy = "default-src 'self'; script-src 'self' 'sha256-SkGtBde7TwQ4s3oqd1KHrxgaDb+q2z949WbaAPqY3oE='; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; frame-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.OnStarting(() =>
            {
                // Library HTML and app frames set their own sandbox policies before the response starts.
                if (context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                    context.Response.Headers.TryAdd("Content-Security-Policy", Policy);
                return Task.CompletedTask;
            });
        }
        await next(context);
    }
}
