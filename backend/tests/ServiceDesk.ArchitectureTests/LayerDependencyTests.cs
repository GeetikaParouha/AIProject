using System.Reflection;

namespace ServiceDesk.ArchitectureTests;

public sealed class LayerDependencyTests
{
    public static TheoryData<string, string[]> AllowedProjectReferences => new()
    {
        { "ServiceDesk.Domain", [] },
        { "ServiceDesk.Application", ["ServiceDesk.Domain"] },
        { "ServiceDesk.Infrastructure", ["ServiceDesk.Application", "ServiceDesk.Domain"] },
        { "ServiceDesk.API", ["ServiceDesk.Application", "ServiceDesk.Domain", "ServiceDesk.Infrastructure"] },
    };

    [Theory]
    [MemberData(nameof(AllowedProjectReferences))]
    public void Project_references_follow_the_inward_dependency_rule(
        string assemblyName,
        string[] allowedProjectReferences)
    {
        var violations = GetReferencedAssemblies(assemblyName)
            .Where(reference => reference.StartsWith("ServiceDesk.", StringComparison.Ordinal))
            .Where(reference => !allowedProjectReferences.Contains(reference, StringComparer.Ordinal))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void Domain_does_not_reference_outer_layers_or_infrastructure_frameworks()
    {
        string[] forbiddenPrefixes =
        [
            "ServiceDesk.Application",
            "ServiceDesk.Infrastructure",
            "ServiceDesk.API",
            "Microsoft.AspNetCore",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.Extensions.Identity",
            "Microsoft.Data.SqlClient",
            "System.Data.SqlClient",
        ];

        var violations = GetReferencedAssemblies("ServiceDesk.Domain")
            .Where(reference => forbiddenPrefixes.Any(prefix => IsSameOrChild(reference, prefix)))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void Production_assemblies_do_not_reference_test_assemblies()
    {
        string[] testAssemblies =
        [
            "ServiceDesk.UnitTests",
            "ServiceDesk.IntegrationTests",
            "ServiceDesk.ArchitectureTests",
        ];

        string[] productionAssemblies =
        [
            "ServiceDesk.Domain",
            "ServiceDesk.Application",
            "ServiceDesk.Infrastructure",
            "ServiceDesk.API",
        ];

        foreach (var assemblyName in productionAssemblies)
        {
            var violations = GetReferencedAssemblies(assemblyName)
                .Where(reference => testAssemblies.Contains(reference, StringComparer.Ordinal))
                .ToArray();

            Assert.Empty(violations);
        }
    }

    private static string[] GetReferencedAssemblies(string assemblyName) =>
        Assembly.Load(assemblyName)
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .OfType<string>()
            .ToArray();

    private static bool IsSameOrChild(string assemblyName, string prefix) =>
        assemblyName.Equals(prefix, StringComparison.Ordinal) ||
        assemblyName.StartsWith($"{prefix}.", StringComparison.Ordinal);
}
