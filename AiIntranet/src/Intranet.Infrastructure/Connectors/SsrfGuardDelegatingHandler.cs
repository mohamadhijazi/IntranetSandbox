namespace Intranet.Infrastructure.Connectors;

/// <summary>Validates every connector destination immediately before the request is sent.</summary>
public sealed class SsrfGuardDelegatingHandler(SsrfGuard guard) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is null) throw new InvalidOperationException("Outbound request URI is missing.");
        await guard.ResolvePublicAddressesAsync(request.RequestUri, cancellationToken);
        return await base.SendAsync(request, cancellationToken);
    }
}
