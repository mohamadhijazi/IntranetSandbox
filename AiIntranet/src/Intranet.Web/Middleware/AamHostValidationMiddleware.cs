using Intranet.Application.Abstractions;
using Intranet.Web.Setup;

namespace Intranet.Web.Middleware;

public sealed class AamHostValidationMiddleware(RequestDelegate next, ILogger<AamHostValidationMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IAlternateAccessMappingStore mappings, IConfiguration configuration, InfrastructureSetup setup)
    {
        var host = context.Request.Host;
        var scheme = context.Request.Scheme;
        var bootstrapHosts = configuration.GetSection("Aam:BootstrapHosts").Get<string[]>() ?? ["localhost", "127.0.0.1", "::1"];
        if (bootstrapHosts.Contains(host.Host.Trim('[', ']'), StringComparer.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }
        if (!setup.Complete)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("Use a configured bootstrap host to complete setup.", context.RequestAborted);
            return;
        }

        var active = await mappings.GetActiveAsync(context.RequestAborted);
        var match = active.FirstOrDefault(mapping =>
            string.Equals(mapping.HostName, host.Host, StringComparison.OrdinalIgnoreCase) &&
            mapping.Port == (host.Port ?? (scheme == "https" ? 443 : 80)) &&
            string.Equals(mapping.Scheme, scheme, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            logger.LogWarning("Rejected request with host outside configured alternate access mappings.");
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (!match.IsCanonical && match.RedirectToCanonical)
        {
            var canonical = active.FirstOrDefault(mapping => mapping.Zone == match.Zone && mapping.IsCanonical);
            if (canonical is not null)
            {
                context.Response.Redirect($"{canonical.Scheme}://{canonical.HostName}{(canonical.Port == 443 ? string.Empty : $":{canonical.Port}")}{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}", permanent: true);
                return;
            }
        }
        await next(context);
    }
}
