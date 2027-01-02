using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests;

/// <summary>
/// Shares one WallowApiFactory with tests in the Identity collection.
/// </summary>
[CollectionDefinition(Name)]
public class IdentityTestCollection : ICollectionFixture<WallowApiFactory>
{
    public const string Name = "Identity";
}

/// <summary>
/// Base for Identity tests using WallowApiFactory and synthetic authentication.
/// Seeds users and OAuth2 clients once under the shared initialization lock.
/// </summary>
[Collection(IdentityTestCollection.Name)]
[Trait("Category", "Integration")]
public class IdentityIntegrationTestBase : WallowIntegrationTestBase
{
    private static readonly IdentityFixture _identityFixture = new();
    private static bool _seeded;
    private static readonly SemaphoreSlim _seedLock = new(1, 1);

    protected IdentityFixture IdentityFixture => _identityFixture;

    public IdentityIntegrationTestBase(WallowApiFactory factory) : base(factory)
    {
    }

    protected TenantId AddTestTenant()
    {
        IdentityDbContext context = ScopedServices.GetRequiredService<IdentityDbContext>();
        Tenant tenant = Tenant.Create("Test", $"test-{Guid.NewGuid():N}", Guid.Empty, TimeProvider.System);
        context.Tenants.Add(tenant);
        return tenant.Id;
    }

    protected Guid AddTestPerson()
    {
        IdentityDbContext context = ScopedServices.GetRequiredService<IdentityDbContext>();
        WallowUser user = WallowUser.Create("Test", "Member", $"user-{Guid.NewGuid():N}@example.invalid", TimeProvider.System);
        context.Users.Add(user);
        return user.Id;
    }

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();

        IdentityDbContext dbContext = ScopedServices.GetRequiredService<IdentityDbContext>();
        await dbContext.Database.EnsureCreatedAsync();

        await _seedLock.WaitAsync();
        try
        {
            if (!_seeded)
            {
                await _identityFixture.SeedAsync(ScopedServices);
                _seeded = true;
            }
        }
        finally
        {
            _seedLock.Release();
        }
    }
}
