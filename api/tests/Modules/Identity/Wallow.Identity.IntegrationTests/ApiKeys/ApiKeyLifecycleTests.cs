using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.ApiKeys;

public sealed class ApiKeyLifecycleTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task AuthenticationResolvesTenantFromCredential_OnlyOwnerInThatTenantCanRevoke()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.New();
        Guid owner = Guid.NewGuid();
        IApiKeyService issuer = ServiceFor(ScopedServices, tenant);
        ApiKeyCreateResult issued = await issuer.CreateApiKeyAsync(
            "Integration key", owner, tenant.Value, ["inquiries.read"], ct: ct);
        issued.Success.Should().BeTrue();
        issued.KeyId.Should().NotBeNullOrEmpty();
        issued.ApiKey.Should().NotBeNullOrEmpty();

        ApiKey row = await ScopedServices.GetRequiredService<IdentityDbContext>()
            .ApiKeys.AsNoTracking().SingleAsync(ct);
        row.Id.Value.ToString().Should().Be(issued.KeyId);
        row.OwnerId.Should().Be(owner);
        row.HashedKey.Should().NotBe(issued.ApiKey);

        // Authentication precedes tenant selection and must read fresh PostgreSQL state.
        await using AsyncServiceScope authentication = Factory.Services.CreateAsyncScope();
        IApiKeyService validator = ServiceFor(authentication.ServiceProvider, default);
        ApiKeyValidationResult result = await validator.ValidateApiKeyAsync(issued.ApiKey!, ct);
        result.IsValid.Should().BeTrue();
        result.TenantId.Should().Be(tenant.Value);
        result.UserId.Should().Be(owner);
        result.KeyId.Should().Be(issued.KeyId);
        result.Scopes.Should().Equal("inquiries.read");

        await using (AsyncServiceScope other = Factory.Services.CreateAsyncScope())
        {
            IApiKeyService foreign = ServiceFor(other.ServiceProvider, TenantId.New());
            (await foreign.ListApiKeysAsync(owner, tenant.Value, ct)).Should().BeEmpty();
            (await foreign.RevokeApiKeyAsync(issued.KeyId!, owner, ct)).Should().BeFalse();
        }

        await using (AsyncServiceScope management = Factory.Services.CreateAsyncScope())
        {
            IApiKeyService manager = ServiceFor(management.ServiceProvider, tenant);
            (await manager.RevokeApiKeyAsync(issued.KeyId!, Guid.NewGuid(), ct)).Should().BeFalse();
            ApiKeyMetadata listed = (await manager.ListApiKeysAsync(owner, tenant.Value, ct))
                .Should().ContainSingle().Which;
            listed.KeyId.Should().Be(issued.KeyId);
            listed.Prefix.Should().Be(issued.Prefix);
            listed.LastUsedAt.Should().NotBeNull();
            (await manager.RevokeApiKeyAsync(listed.KeyId, owner, ct)).Should().BeTrue();
            (await manager.RevokeApiKeyAsync(listed.KeyId, owner, ct)).Should().BeTrue();
        }

        (await issuer.ListApiKeysAsync(owner, tenant.Value, ct)).Should().BeEmpty();
        IApiKeyRepository keys = authentication.ServiceProvider.GetRequiredService<IApiKeyRepository>();
        (await keys.TryRecordUsageAsync(row.Id, ct)).Should().BeFalse();
        (await validator.ValidateApiKeyAsync(issued.ApiKey!, ct)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task BearerAuthentication_ManagementUsesTenantResolvedAfterTheIdentityContext()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.New();
        Guid owner = Guid.NewGuid();
        IApiKeyService issuer = ServiceFor(ScopedServices, tenant);
        ApiKeyCreateResult issued = await issuer.CreateApiKeyAsync("Bearer owner", owner, tenant.Value, ct: ct);
        issued.Success.Should().BeTrue();

        await using AsyncServiceScope request = Factory.Services.CreateAsyncScope();
        IServiceProvider services = request.ServiceProvider;
        // The factory supplies an already-resolved ITenantContext for synthetic requests.
        TenantContext current = (TenantContext)services.GetRequiredService<ITenantContext>();
        current.Clear();
        IdentityDbContext earlyContext = services.GetRequiredService<IdentityDbContext>();
        earlyContext.CurrentTenantId.Should().Be(default(TenantId));

        // OpenIddict can resolve the context before tenant middleware selects the organization.
        current.SetTenant(tenant);
        IApiKeyService manager = services.GetRequiredService<IApiKeyService>();
        (await manager.ListApiKeysAsync(owner, tenant.Value, ct))
            .Should().ContainSingle().Which.KeyId.Should().Be(issued.KeyId);
        (await manager.RevokeApiKeyAsync(issued.KeyId!, owner, ct)).Should().BeTrue();
    }

    [Fact]
    public async Task OwnerCount_IncludesActiveKeysAcrossTenants_ExcludesExpiredRevokedAndOtherOwners()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid owner = Guid.NewGuid();
        TenantId first = TenantId.New();
        TenantId second = TenantId.New();
        IApiKeyService service = ServiceFor(ScopedServices, first);
        ApiKeyCreateResult issued = await service.CreateApiKeyAsync("First", owner, first.Value, ct: ct);
        issued.Success.Should().BeTrue();
        (await service.CreateApiKeyAsync("Other owner", Guid.NewGuid(), first.Value, ct: ct)).Success.Should().BeTrue();

        // Persist an expired row directly so the test does not depend on creation-time input validation.
        IApiKeyRepository repository = ScopedServices.GetRequiredService<IApiKeyRepository>();
        ApiKey expired = ApiKey.Create(first, owner, Guid.NewGuid().ToString("N"),
            "Expired", [], DateTimeOffset.UtcNow.AddDays(-1), owner, TimeProvider.System);
        await repository.AddAsync(expired, ct);
        (await repository.TryRecordUsageAsync(expired.Id, ct)).Should().BeFalse();

        await using AsyncServiceScope other = Factory.Services.CreateAsyncScope();
        IApiKeyService secondService = ServiceFor(other.ServiceProvider, second);
        (await secondService.CreateApiKeyAsync("Second", owner, second.Value, ct: ct)).Success.Should().BeTrue();

        (await service.GetApiKeyCountAsync(owner, ct)).Should().Be(2);
        (await service.RevokeApiKeyAsync(issued.KeyId!, owner, ct)).Should().BeTrue();
        (await secondService.GetApiKeyCountAsync(owner, ct)).Should().Be(1);
    }

    private static IApiKeyService ServiceFor(IServiceProvider services, TenantId tenant)
    {
        IApiKeyService service = services.GetRequiredService<IApiKeyService>();
        services.GetRequiredService<IdentityDbContext>().SetTenant(tenant);
        return service;
    }
}
