using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Intranet.Security;

public static class AuthenticationServiceCollectionExtensions
{
    public static IServiceCollection AddIntranetAuthentication(this IServiceCollection services, bool requireHttps)
    {
        services.AddScoped<CookieAccountValidationEvents>();
        services.AddScoped<PersonalAccessTokenService>();
        services.AddScoped<PersonalAccessTokenValidator>();
        services.AddScoped<PasswordSignInService>();
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = "IntranetSelector";
                options.DefaultChallengeScheme = "IntranetSelector";
                options.DefaultSignInScheme = "IntranetCookie";
            })
            .AddPolicyScheme("IntranetSelector", "Cookie or scoped PAT", options =>
            {
                options.ForwardDefaultSelector = context => context.Request.Headers.Authorization.ToString()
                    .StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? "PersonalAccessToken" : "IntranetCookie";
            })
            .AddCookie("IntranetCookie", options =>
            {
                options.Cookie.Name = requireHttps ? "__Host-Intranet.Auth" : "Intranet.Auth";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = requireHttps
                    ? CookieSecurePolicy.Always
                    : CookieSecurePolicy.SameAsRequest;
                options.EventsType = typeof(CookieAccountValidationEvents);
                options.LoginPath = "/login";
                options.AccessDeniedPath = "/auth/denied";
            })
            .AddScheme<AuthenticationSchemeOptions, PersonalAccessTokenAuthenticationHandler>("PersonalAccessToken", _ => { });
        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build();
        });
        return services;
    }
}
