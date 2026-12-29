using Microsoft.Extensions.DependencyInjection;
using Wallow.Tests.Common.Factories;

namespace Wallow.Tests.Common.Bases;

/// <summary>
/// Provides an authenticated test client, service scope and synthetic identity helpers.
/// </summary>
[Trait("Category", "Integration")]
public abstract class WallowIntegrationTestBase : IAsyncLifetime
{
    protected WallowApiFactory Factory { get; }
    protected HttpClient Client { get; }
    private IServiceScope? _scope;
    protected IServiceProvider ScopedServices { get; private set; } = null!;

    protected WallowIntegrationTestBase(WallowApiFactory factory)
    {
        Factory = factory;
        Client = factory.CreateClient();
        Client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
    }

    public virtual ValueTask InitializeAsync()
    {
        _scope = Factory.Services.CreateScope();
        ScopedServices = _scope.ServiceProvider;
        return ValueTask.CompletedTask;
    }

    public virtual ValueTask DisposeAsync()
    {
        _scope?.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    protected void SetTestUser(string userId, string roles = "User")
    {
        // Convert non-GUID strings to deterministic GUIDs for consistent claim handling
        string userIdValue = Guid.TryParse(userId, out Guid parsed)
            ? parsed.ToString()
            : GenerateGuidFromString(userId).ToString();

        Client.DefaultRequestHeaders.Remove("X-Test-User-Id");
        Client.DefaultRequestHeaders.Remove("X-Test-Roles");
        Client.DefaultRequestHeaders.Remove("X-Test-Global-Admin");
        Client.DefaultRequestHeaders.Add("X-Test-User-Id", userIdValue);
        Client.DefaultRequestHeaders.Add("X-Test-Roles", roles);
    }

    /// <summary>
    /// Adds the global-admin test claim. SetTestUser clears this override.
    /// </summary>
    protected void SetTestGlobalAdmin()
    {
        Client.DefaultRequestHeaders.Remove("X-Test-Global-Admin");
        Client.DefaultRequestHeaders.Add("X-Test-Global-Admin", "true");
    }

    protected void SetTestTenant(Guid tenantId)
    {
        Client.DefaultRequestHeaders.Remove("X-Test-Tenant-Id");
        Client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenantId.ToString("D"));
    }

    /// <summary>
    /// Omits the organization claim from the synthetic principal.
    /// </summary>
    protected void SetTestNoOrganization()
    {
        Client.DefaultRequestHeaders.Remove("X-Test-No-Organization");
        Client.DefaultRequestHeaders.Add("X-Test-No-Organization", "true");
    }

    private static Guid GenerateGuidFromString(string input)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(input));
        return new Guid(hash.AsSpan(0, 16));
    }
}
