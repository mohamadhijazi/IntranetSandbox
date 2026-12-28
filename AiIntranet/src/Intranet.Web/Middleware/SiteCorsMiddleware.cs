using System.Text.Json;
using Intranet.Application.Abstractions;

namespace Intranet.Web.Middleware;

/// <summary>Applies exact per-site allowlists. Credentialed requests never receive wildcard origins.</summary>
public sealed class SiteCorsMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ISiteCollectionStore sites)
    {
        var origin = context.Request.Headers["Origin"].ToString();
        if (string.IsNullOrWhiteSpace(origin))
        {
            await next(context);
            return;
        }

        var site = await ResolveSiteAsync(context, sites);
        if (site is null || !IsAllowed(site.CorsAllowedOriginsJson, origin))
        {
            if (HttpMethods.IsOptions(context.Request.Method)) context.Response.StatusCode = StatusCodes.Status403Forbidden;
            else await next(context);
            return;
        }

        context.Response.Headers["Access-Control-Allow-Origin"] = origin;
        context.Response.Headers["Access-Control-Allow-Credentials"] = "true";
        context.Response.Headers.Append("Vary", "Origin");
        context.Response.Headers["Access-Control-Expose-Headers"] = "ETag, Location, Content-Disposition, Content-Range, X-Correlation-Id";
        if (HttpMethods.IsOptions(context.Request.Method))
        {
            context.Response.Headers["Access-Control-Allow-Methods"] = "GET, HEAD, POST, PUT, PATCH, DELETE, OPTIONS";
            context.Response.Headers["Access-Control-Allow-Headers"] = "Authorization, Content-Type, If-Match, If-None-Match, Idempotency-Key, X-Correlation-Id, X-Preview-Token, X-Client-Locale, X-File-Name, X-File-Metadata, X-CSRF-TOKEN";
            context.Response.Headers["Access-Control-Max-Age"] = "300";
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }
        await next(context);
    }

    private static async Task<Intranet.Domain.Entities.SiteCollection?> ResolveSiteAsync(HttpContext context, ISiteCollectionStore sites)
    {
        var segments = context.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (segments.Length >= 4 && segments[0] == "api" && segments[1] == "v1" && segments[2] == "sites")
        {
            if (segments[3] == "by-slug" && segments.Length >= 5) return await sites.GetBySlugAsync(segments[4], context.RequestAborted);
            if (Guid.TryParse(segments[3], out var id)) return await sites.GetByIdAsync(id, context.RequestAborted);
            return await sites.GetBySlugAsync(segments[3], context.RequestAborted);
        }
        if (segments.Length >= 2 && segments[0] == "sites") return await sites.GetBySlugAsync(segments[1], context.RequestAborted);
        return null;
    }

    private static bool IsAllowed(string json, string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var requested) || requested.Scheme is not ("https" or "http")) return false;
        try
        {
            var allowed = JsonSerializer.Deserialize<string[]>(json) ?? [];
            var normalized = requested.GetLeftPart(UriPartial.Authority).TrimEnd('/');
            return allowed.Any(value => Uri.TryCreate(value, UriKind.Absolute, out var candidate) &&
                string.Equals(candidate.GetLeftPart(UriPartial.Authority).TrimEnd('/'), normalized, StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException) { return false; }
    }
}
