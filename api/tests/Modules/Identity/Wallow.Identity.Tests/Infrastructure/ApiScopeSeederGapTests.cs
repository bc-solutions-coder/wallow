using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Data;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class ApiScopeSeederGapTests : IDisposable
{
    private readonly IdentityDbContext _dbContext;
    private readonly ILogger<ApiScopeSeeder> _logger;
    private readonly ApiScopeSeeder _seeder;

    public ApiScopeSeederGapTests()
    {
        TenantContext tenantContext = new();
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        IDataProtectionProvider dataProtectionProvider = DataProtectionProvider.Create("Wallow.Identity.Tests");
        _dbContext = new IdentityDbContext(options, dataProtectionProvider);
        _logger = Substitute.For<ILogger<ApiScopeSeeder>>();
        _seeder = new ApiScopeSeeder(_logger);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task SeedAsync_WhenEmpty_SeedsExactlyTwentyOneScopes()
    {
        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        int count = await _dbContext.ApiScopes.IgnoreQueryFilters().CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        count.Should().Be(21);
    }

    [Fact]
    public async Task SeedAsync_WhenSomeScopesExist_OnlySeedsMissingOnes()
    {

        ApiScope existingScope = ApiScope.Create("users.read", "Read Users", "Identity",
            "Access to read user profiles and data", isDefault: true);
        _dbContext.ApiScopes.Add(existingScope);
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        int preCount = await _dbContext.ApiScopes.IgnoreQueryFilters().CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        preCount.Should().Be(1);

        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        int totalCount = await _dbContext.ApiScopes.IgnoreQueryFilters().CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        totalCount.Should().Be(21);


        int usersReadCount = await _dbContext.ApiScopes
            .IgnoreQueryFilters()
            .CountAsync(s => s.Code == "users.read", cancellationToken: TestContext.Current.CancellationToken);
        usersReadCount.Should().Be(1);
    }

    [Fact]
    public async Task SeedAsync_WhenMultipleScopesExist_OnlySeedsRemaining()
    {

        _dbContext.ApiScopes.Add(ApiScope.Create("storage.read", "Read Storage", "Storage",
            "Access to read files and storage data", isDefault: true));
        _dbContext.ApiScopes.Add(ApiScope.Create("users.read", "Read Users", "Identity",
            "Access to read user profiles and data", isDefault: true));
        _dbContext.ApiScopes.Add(ApiScope.Create("notifications.read", "Read Notifications", "Notifications",
            "Access to read notifications"));
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        int totalCount = await _dbContext.ApiScopes.IgnoreQueryFilters().CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        totalCount.Should().Be(21);
    }

    [Fact]
    public async Task SeedAsync_SeedsAllExpectedScopeCodes()
    {
        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        List<string> codes = await _dbContext.ApiScopes
            .IgnoreQueryFilters()
            .Select(s => s.Code)
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        codes.Should().BeEquivalentTo([
            "users.read",
            "users.write",
            "users.manage",
            "roles.read",
            "roles.write",
            "roles.manage",
            "organizations.read",
            "organizations.write",
            "organizations.manage",
            "apikeys.read",
            "apikeys.write",
            "apikeys.manage",
            "storage.read",
            "storage.write",
            "notifications.read",
            "notifications.write",
            "configuration.read",
            "configuration.manage",
            "inquiries.read",
            "inquiries.write",
            "webhooks.manage"
        ]);
    }

    [Fact]
    public async Task SeedAsync_SeedsAllExpectedCategories()
    {
        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        List<string> categories = await _dbContext.ApiScopes
            .IgnoreQueryFilters()
            .Select(s => s.Category)
            .Distinct()
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        categories.Should().BeEquivalentTo([
            "Identity", "Storage", "Notifications", "Configuration", "Inquiries", "Platform"
        ]);
    }

    [Fact]
    public async Task SeedAsync_NonDefaultScopes_HaveIsDefaultFalse()
    {
        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        List<ApiScope> nonDefaultScopes = await _dbContext.ApiScopes
            .IgnoreQueryFilters()
            .Where(s => !s.IsDefault)
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        nonDefaultScopes.Should().NotBeEmpty();
        nonDefaultScopes.Select(s => s.Code).Should().Contain("webhooks.manage");
    }

    [Fact]
    public async Task SeedAsync_AllScopes_HaveDescriptions()
    {
        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        List<ApiScope> scopes = await _dbContext.ApiScopes.IgnoreQueryFilters().ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        scopes.Should().AllSatisfy(s => s.Description.Should().NotBeNullOrWhiteSpace());
    }

    [Fact]
    public async Task SeedAsync_AllScopes_HaveDisplayNames()
    {
        await _seeder.SeedAsync(_dbContext, TestContext.Current.CancellationToken);

        List<ApiScope> scopes = await _dbContext.ApiScopes.IgnoreQueryFilters().ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        scopes.Should().AllSatisfy(s => s.DisplayName.Should().NotBeNullOrWhiteSpace());
    }

    [Fact]
    public async Task SeedAsync_WithCancellationToken_PropagatesToken()
    {
        using CancellationTokenSource cts = new();
        await _seeder.SeedAsync(_dbContext, cts.Token);

        int count = await _dbContext.ApiScopes.IgnoreQueryFilters().CountAsync(cancellationToken: TestContext.Current.CancellationToken);
        count.Should().Be(21);
    }

    [Fact]
    public async Task SeedAsync_WithCancelledToken_ThrowsOperationCancelled()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        Func<Task> act = () => _seeder.SeedAsync(_dbContext, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
