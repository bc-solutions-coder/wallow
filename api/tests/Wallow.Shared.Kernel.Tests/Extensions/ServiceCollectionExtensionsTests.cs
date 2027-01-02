using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Kernel.Tests.Extensions;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddSharedKernel_RegistersTimeProvider()
    {
        ServiceCollection services = new();

        services.AddSharedKernel();

        ServiceProvider provider = services.BuildServiceProvider();
        TimeProvider timeProvider = provider.GetRequiredService<TimeProvider>();
        timeProvider.Should().Be(TimeProvider.System);
    }

    [Fact]
    public void KernelLeavesVerifiedTenantBindingToInfrastructure()
    {
        ServiceCollection services = new();
        services.AddSharedKernel();
        services.Should().NotContain(d => d.ServiceType == typeof(ITenantContext));
        Type[] types = typeof(ITenantContext).Assembly.GetTypes();
        types.Should().NotContain(t => t.Name == "AmbientTenant" || t.Name == "ITenantContextSetter"
            || t.Name == "TenantContextFactory" || t.Name == "TenantContext");
    }

    [Fact]
    public void AddSharedKernel_RegistersTenantSaveChangesInterceptor_AsSingleton()
    {
        ServiceCollection services = new();

        services.AddSharedKernel();

        ServiceDescriptor? descriptor = services.FirstOrDefault(
            d => d.ServiceType == typeof(TenantSaveChangesInterceptor));
        descriptor.Should().NotBeNull();
        descriptor.Lifetime.Should().Be(ServiceLifetime.Singleton);
    }

    [Fact]
    public void AddSharedKernel_CanResolveAllRegisteredServices()
    {
        ServiceCollection services = new();

        services.AddSharedKernel();

        ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IServiceProvider sp = scope.ServiceProvider;

        sp.GetRequiredService<TimeProvider>().Should().NotBeNull();
        sp.GetRequiredService<TenantSaveChangesInterceptor>().Should().NotBeNull();
    }

    [Fact]
    public void AddSharedKernel_ReturnsServiceCollection_ForChaining()
    {
        ServiceCollection services = new();

        IServiceCollection result = services.AddSharedKernel();

        result.Should().BeSameAs(services);
    }
}
