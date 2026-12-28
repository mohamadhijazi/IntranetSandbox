using Intranet.Application.Abstractions;
using Intranet.Web.Health;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Intranet.Tests.Unit;

public sealed class ReadinessHealthCheckTests
{
    [Fact]
    public async Task Reports_healthy_when_database_and_enabled_dependencies_are_available()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Search:Enabled"] = "true",
                ["Vault:Enabled"] = "true",
                ["Smtp:Enabled"] = "true"
            })
            .Build();
        var probes = new[]
        {
            new HealthyProbe("core-database"),
            new HealthyProbe("search"),
            new HealthyProbe("vault"),
            new HealthyProbe("smtp")
        };

        var result = await new ReadinessHealthCheck(configuration, probes)
            .CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task Reports_unhealthy_when_core_database_probe_is_missing()
    {
        var configuration = new ConfigurationBuilder().Build();

        var result = await new ReadinessHealthCheck(configuration, [])
            .CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    private sealed class HealthyProbe(string name) : IReadinessProbe
    {
        public string Name => name;

        public Task<bool> CheckAsync(CancellationToken ct) => Task.FromResult(true);
    }
}
