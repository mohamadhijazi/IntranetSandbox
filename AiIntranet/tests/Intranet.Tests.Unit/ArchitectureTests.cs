using Xunit;

namespace Intranet.Tests.Unit;

public sealed class ArchitectureTests
{
    [Fact]
    public void Domain_does_not_reference_forbidden_framework_or_outer_layer_assemblies()
    {
        var domainAssembly = typeof(Intranet.Domain.Class1).Assembly;
        var referencedAssemblies = domainAssembly.GetReferencedAssemblies();
        var forbiddenPrefixes = new[]
        {
            "Microsoft.AspNetCore",
            "Microsoft.EntityFrameworkCore",
            "Dapper",
            "MailKit",
            "Intranet.Data",
            "Intranet.Infrastructure"
        };

        Assert.DoesNotContain(referencedAssemblies, assembly =>
            forbiddenPrefixes.Any(prefix => assembly.Name!.StartsWith(prefix, StringComparison.Ordinal)));
    }

    [Fact]
    public void Application_does_not_reference_outer_layer_assemblies()
    {
        var applicationAssembly = typeof(Intranet.Application.Class1).Assembly;
        var referencedAssemblies = applicationAssembly.GetReferencedAssemblies();
        var forbiddenNames = new[]
        {
            "Intranet.Web",
            "Intranet.Data",
            "Intranet.Infrastructure",
            "Intranet.Providers"
        };

        Assert.DoesNotContain(referencedAssemblies, assembly => forbiddenNames.Contains(assembly.Name, StringComparer.Ordinal));
    }
}
