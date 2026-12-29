using Microsoft.Extensions.DependencyInjection;

namespace Wallow.Identity.IntegrationTests.Resilience;

/// <summary>
/// Resilience fixture setup with no test methods.
/// </summary>
[Collection("IdentityResilience")]
[Trait("Category", "Integration")]
public sealed class IdentityResilienceCircuitBreakerTests : IAsyncLifetime
{
    private readonly IdentityResilienceTestFactory _factory;
    private IServiceScope? _scope;

    public IdentityResilienceCircuitBreakerTests(IdentityResilienceTestFactory factory)
    {
        _factory = factory;
    }

    public ValueTask InitializeAsync()
    {
        _ = _factory.CreateClient();
        _scope = _factory.Services.CreateScope();
        _factory.SetupAllEndpointsReturn500();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _scope?.Dispose();
        return ValueTask.CompletedTask;
    }
}
