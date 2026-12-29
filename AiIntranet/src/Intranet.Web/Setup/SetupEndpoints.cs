using Intranet.Application.Abstractions;
using Intranet.Security;

namespace Intranet.Web.Setup;

public static class SetupEndpoints
{
    public static bool IsSetupResource(PathString path) =>
        path.Equals("/setup") || path.Equals("/setup/") || path.Equals("/setup.js") ||
        path.Equals("/entry.css") || path.Equals("/themes.css") || path.Equals("/appearance.js") || path.Equals("/about.js") ||
        path.Equals("/vendor/vue/vue.esm-browser.prod.js") ||
        path.StartsWithSegments("/api/v1/setup");

    public static void MapInfrastructureSetup(this WebApplication app)
    {
        app.MapGet("/setup", (IWebHostEnvironment environment) =>
            Results.File(Path.Combine(environment.WebRootPath, "setup.html"), "text/html; charset=utf-8"))
            .AllowAnonymous();

        var setup = app.MapGroup("/api/v1/setup").AllowAnonymous();
        setup.MapGet("/labels/{locale}", (string locale) => Intranet.Data.UiLabels.Supports(locale)
            ? Results.Ok(Intranet.Data.UiLabels.For(locale)) : Results.NotFound());
        setup.MapGet("/status", async (InfrastructureSetup installation, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (installation.Unavailable) await installation.InitializeAsync(ct);
            return await installation.StatusAsync();
        });

        // Database-backed antiforgery keys do not exist during bootstrap. Only accept
        // JSON posts carrying the token read from the same-origin status response.
        setup.MapPost("/database", (ConfigureDatabaseRequest request, InfrastructureSetup installation,
            HttpContext context, CancellationToken ct) =>
            installation.AcceptsToken(context.Request.Headers["X-Setup-Token"])
                ? installation.ConfigureDatabaseAsync(request, replace: false, ct)
                : Task.FromResult(InvalidToken()));

        setup.MapPost("/admin", (CreateFirstAdminRequest request, InfrastructureSetup installation,
            PasswordSignInService passwords, ISecretProvider secrets, HttpContext context, CancellationToken ct) =>
            installation.AcceptsToken(context.Request.Headers["X-Setup-Token"])
                ? installation.CreateAdminAsync(request, passwords, secrets, ct)
                : Task.FromResult(InvalidToken()));

        var database = app.MapGroup("/api/v1/admin/database").RequireAuthorization(policy => policy.RequireRole("GlobalAdmin"));
        database.MapGet("/configure", (IDatabaseConfigurationService settings) => Results.Ok(new
        {
            configured = settings.Current is not null, provider = settings.Current?.Provider.ToString(),
            deploymentManaged = settings.IsDeploymentManaged
        }));
        database.MapPost("/configure", (ConfigureDatabaseRequest request, InfrastructureSetup installation, CancellationToken ct) =>
            installation.ConfigureDatabaseAsync(request, replace: true, ct));
    }

    private static IResult InvalidToken() => Results.BadRequest(new
    {
        code = "INVALID_SETUP_TOKEN", message = "The setup session expired. Reload the page and try again."
    });
}
