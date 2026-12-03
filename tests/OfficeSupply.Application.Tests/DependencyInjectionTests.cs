using Microsoft.Extensions.DependencyInjection;
using OfficeSupply.Application;

namespace OfficeSupply.Application.Tests;

public sealed class DependencyInjectionTests
{
    [Fact]
    public void AddApplication_RegistersSystemTimeProvider_AsSingleton()
    {
        var services = new ServiceCollection();

        services.AddApplication();

        var descriptor = Assert.Single(services, service => service.ServiceType == typeof(TimeProvider));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        Assert.Same(TimeProvider.System, descriptor.ImplementationInstance);
    }
}
