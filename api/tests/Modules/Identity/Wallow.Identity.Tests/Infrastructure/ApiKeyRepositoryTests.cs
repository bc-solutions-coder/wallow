using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Infrastructure.Repositories;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class ApiKeyRepositoryTests : IDisposable
{
    private readonly IdentityDbContext _context;
    private readonly ApiKeyRepository _sut;
    private readonly TenantId _tenantId = TenantId.New();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _createdBy = Guid.NewGuid();

    public ApiKeyRepositoryTests()
    {
        ITenantContext tenantContext = Substitute.For<ITenantContext>();
        tenantContext.TenantId.Returns(_tenantId);
        tenantContext.IsResolved.Returns(true);

        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new TenantSaveChangesInterceptor(tenantContext))
            .Options;

        _context = new IdentityDbContext(options, new EphemeralDataProtectionProvider());
        _sut = new ApiKeyRepository(_context, TimeProvider.System, tenantContext);
    }

    public void Dispose()
    {
        _context.Dispose();
        GC.SuppressFinalize(this);
    }

    private ApiKey CreateApiKey(
        Guid? ownerId = null,
        string hashedKey = "hash-abc123",
        string displayName = "Test Key")
    {
        return ApiKey.Create(
            _tenantId,
            ownerId ?? _ownerId,
            hashedKey,
            displayName,
            ["read", "write"],
            expiresAt: null,
            _createdBy,
            TimeProvider.System);
    }

    [Fact]
    public async Task AddAsync_PersistsApiKey()
    {
        ApiKey key = CreateApiKey();

        await _sut.AddAsync(key, CancellationToken.None);

        ApiKey? found = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == key.Id, cancellationToken: TestContext.Current.CancellationToken);
        found.Should().NotBeNull();
        found!.DisplayName.Should().Be("Test Key");
        found.OwnerId.Should().Be(_ownerId);
        found.HashedKey.Should().Be("hash-abc123");
    }

    [Fact]
    public async Task PreAuthenticationLookup_CanIdentifyTheTenantWithoutExposingItsKeysForManagement()
    {
        ApiKey key = CreateApiKey();
        await _sut.AddAsync(key, TestContext.Current.CancellationToken);
        _context.ChangeTracker.Clear();
        _context.SetTenant(default);

        ApiKey? credential = await _sut.GetByHashAsync(key.HashedKey, TestContext.Current.CancellationToken);

        credential!.TenantId.Should().Be(_tenantId);
        _context.ChangeTracker.Entries<ApiKey>().Should().BeEmpty();
        _context.SetTenant(TenantId.New());
        (await _sut.GetByIdAsync(key.Id, TestContext.Current.CancellationToken)).Should().BeNull();
        (await _sut.ListByTenantAsync(_tenantId.Value, TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task GetByHashAsync_WhenExists_ReturnsApiKey()
    {
        ApiKey key = CreateApiKey(hashedKey: "unique-hash");
        _context.ApiKeys.Add(key);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        ApiKey? result = await _sut.GetByHashAsync("unique-hash", _tenantId.Value, CancellationToken.None);

        result.Should().NotBeNull();
        result!.HashedKey.Should().Be("unique-hash");
    }

    [Fact]
    public async Task GetByHashAsync_WhenNotExists_ReturnsNull()
    {
        ApiKey? result = await _sut.GetByHashAsync("nonexistent-hash", _tenantId.Value, CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetByHashAsync_WhenDifferentTenant_ReturnsNull()
    {
        ApiKey key = CreateApiKey(hashedKey: "tenant-specific-hash");
        _context.ApiKeys.Add(key);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        ApiKey? result = await _sut.GetByHashAsync("tenant-specific-hash", Guid.NewGuid(), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task ListByOwnerAsync_ReturnsMatchingKeys()
    {
        ApiKey key1 = CreateApiKey(hashedKey: "hash-1", displayName: "Key 1");
        ApiKey key2 = CreateApiKey(hashedKey: "hash-2", displayName: "Key 2");
        ApiKey key3 = CreateApiKey(ownerId: Guid.NewGuid(), hashedKey: "hash-3", displayName: "Key 3");
        _context.ApiKeys.AddRange(key1, key2, key3);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        List<ApiKey> result = await _sut.ListByOwnerAsync(_ownerId, _tenantId.Value, CancellationToken.None);

        result.Should().HaveCount(2);
        result.Should().AllSatisfy(k => k.OwnerId.Should().Be(_ownerId));
    }

    [Fact]
    public async Task ListByOwnerAsync_WhenNoMatch_ReturnsEmptyList()
    {
        ApiKey key = CreateApiKey(hashedKey: "hash-1");
        _context.ApiKeys.Add(key);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        List<ApiKey> result = await _sut.ListByOwnerAsync(Guid.NewGuid(), _tenantId.Value, CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ListByOwnerAsync_WhenDifferentTenant_ReturnsEmptyList()
    {
        ApiKey key = CreateApiKey(hashedKey: "hash-1");
        _context.ApiKeys.Add(key);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        List<ApiKey> result = await _sut.ListByOwnerAsync(_ownerId, Guid.NewGuid(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task AddAsync_PersistsAllFields()
    {
        DateTimeOffset expiry = DateTimeOffset.UtcNow.AddDays(30);
        ApiKey key = ApiKey.Create(
            _tenantId,
            _ownerId,
            "hash-full",
            "Full Key",
            ["scope-a", "scope-b", "scope-c"],
            expiry,
            _createdBy,
            TimeProvider.System);

        await _sut.AddAsync(key, CancellationToken.None);

        ApiKey? found = await _context.ApiKeys.FirstOrDefaultAsync(k => k.Id == key.Id, cancellationToken: TestContext.Current.CancellationToken);
        found.Should().NotBeNull();
        found!.TenantId.Should().Be(_tenantId);
        found.OwnerId.Should().Be(_ownerId);
        found.CreatedBy.Should().Be(_createdBy);
        found.HashedKey.Should().Be("hash-full");
        found.DisplayName.Should().Be("Full Key");
        found.Scopes.Should().BeEquivalentTo(["scope-a", "scope-b", "scope-c"]);
        found.ExpiresAt.Should().Be(expiry);
        found.IsRevoked.Should().BeFalse();
    }
}
