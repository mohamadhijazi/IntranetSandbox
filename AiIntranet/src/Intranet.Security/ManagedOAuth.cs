using System.Net.Http.Headers;
using System.Text.Json;
using Intranet.Application.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Intranet.Security;

internal static class ManagedOAuth
{
    public static void Register(IServiceCollection services, AuthenticationBuilder authentication)
    {
        var scheme = SetupAuthentication.Scheme("OAuth2");
        authentication.AddOAuth(scheme, "OAuth 2.0", _ => { });
        services.AddOptions<OAuthOptions>(scheme).Configure<SetupAuthentication, IServiceScopeFactory>((options, setup, scopes) =>
        {
            var provider = setup.Managed.Single(p => p.Type == "OAuth2");
            options.SignInScheme = "IntranetCookie";
            options.CallbackPath = provider.CallbackPath!;
            options.ClientId = provider.ClientId!;
            // Only the reference is retained in the options cache.
            options.ClientSecret = provider.SecretRef!;
            options.AuthorizationEndpoint = provider.AuthorizationEndpoint!;
            options.TokenEndpoint = provider.TokenEndpoint!;
            options.UserInformationEndpoint = provider.UserInfoEndpoint!;
            options.UsePkce = true;
            options.SaveTokens = false;
            options.BackchannelHttpHandler = new TokenHandler(scopes, new Uri(options.TokenEndpoint), provider.SecretRef!);
            foreach (var value in provider.Scopes!.Split(' ', StringSplitOptions.RemoveEmptyEntries)) options.Scope.Add(value);
            options.Events.OnCreatingTicket = async ticket =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, options.UserInformationEndpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ticket.AccessToken);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                var ct = ticket.HttpContext.RequestAborted;
                using var response = await ticket.Backchannel.SendAsync(request, ct);
                response.EnsureSuccessStatusCode();
                using var profile = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                string? Claim(string key) => profile.RootElement.TryGetProperty(key, out var value) &&
                    value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True ? value.ToString() : null;
                var provisioner = ticket.HttpContext.RequestServices.GetRequiredService<ExternalLoginProvisioner>();
                ticket.Principal = await provisioner.ProvisionAsync(provider.Name, Claim(provider.SubjectClaim!) ?? "",
                    Claim(provider.EmailClaim!), bool.TryParse(Claim("email_verified"), out var verified) && verified,
                    Claim("name"), provider.AutoProvision, provider.RequireVerifiedEmail, ct)
                    ?? throw new InvalidOperationException("This account cannot sign in.");
            };
            options.Events.OnRemoteFailure = failure =>
            {
                failure.HandleResponse();
                failure.Response.Redirect("/login?error=external");
                return Task.CompletedTask;
            };
        });
    }

    private sealed class TokenHandler(IServiceScopeFactory scopes, Uri endpoint, string reference)
        : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post)
            {
                if (request.RequestUri != endpoint || request.Content is null) throw new InvalidOperationException("Invalid token endpoint.");
                await using var scope = scopes.CreateAsyncScope();
                var secrets = scope.ServiceProvider.GetRequiredService<ISecretProvider>();
                var values = QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(ct));
                values["client_secret"] = await secrets.GetSecretAsync(reference, ct);
                request.Content.Dispose();
                request.Content = new FormUrlEncodedContent(values.ToDictionary(pair => pair.Key, pair => pair.Value.ToString()));
            }
            return await base.SendAsync(request, ct);
        }
    }
}
