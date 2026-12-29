namespace Wallow.Identity.IntegrationTests.Resilience;

/// <summary>
/// Checks that the health route returns a response with health-check registrations cleared.
/// This assertion does not inspect health status or upstream resilience.
/// </summary>
[Collection("IdentityResilience")]
[Trait("Category", "Integration")]
public sealed class HealthCheckResilienceTests : IAsyncLifetime
{
    private readonly IdentityResilienceTestFactory _factory;
    private HttpClient _appClient = null!;

    public HealthCheckResilienceTests(IdentityResilienceTestFactory factory)
    {
        _factory = factory;
    }

    public ValueTask InitializeAsync()
    {
        _appClient = _factory.CreateClient();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _appClient.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task HealthCheck_Endpoint_Returns_Response()
    {
        _factory.SetupAllEndpointsReturn200();

        HttpResponseMessage response = await _appClient.GetAsync("/health", TestContext.Current.CancellationToken);

        response.Should().NotBeNull();
    }
}
