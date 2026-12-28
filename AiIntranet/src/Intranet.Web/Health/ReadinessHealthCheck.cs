using Intranet.Application.Abstractions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Intranet.Web.Health;

public sealed class ReadinessHealthCheck(
    IConfiguration configuration,
    IEnumerable<IReadinessProbe> probes) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var requiredNames = new List<string> { "core-database" };
        AddWhenEnabled("Search", "search");
        AddWhenEnabled("Vault", "vault");
        AddWhenEnabled("Smtp", "smtp");

        var availableProbes = probes.ToDictionary(probe => probe.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var name in requiredNames)
        {
            if (!availableProbes.TryGetValue(name, out var probe))
            {
                return HealthCheckResult.Unhealthy("A required dependency health check is not configured.");
            }

            try
            {
                if (!await probe.CheckAsync(cancellationToken))
                {
                    return HealthCheckResult.Unhealthy("A required dependency is unavailable.");
                }
            }
            catch
            {
                return HealthCheckResult.Unhealthy("A required dependency is unavailable.");
            }
        }

        return HealthCheckResult.Healthy();

        void AddWhenEnabled(string section, string probeName)
        {
            if (configuration.GetValue<bool>($"{section}:Enabled"))
            {
                requiredNames.Add(probeName);
            }
        }
    }
}
