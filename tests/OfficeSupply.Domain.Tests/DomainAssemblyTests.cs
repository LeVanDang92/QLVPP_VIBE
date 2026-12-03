using System.Reflection;

namespace OfficeSupply.Domain.Tests;

public sealed class DomainAssemblyTests
{
    [Fact]
    public void DomainAssembly_ReferencedAssemblies_UsesOnlySystemLibraries()
    {
        var domain = Assembly.Load("OfficeSupply.Domain");

        Assert.All(domain.GetReferencedAssemblies(),
            reference => Assert.StartsWith("System.", reference.Name, StringComparison.Ordinal));
    }
}
