using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.Memberships;

/// <summary>
/// Checks membership reads and deletion against PostgreSQL, including reads across ambient tenants.
/// Seeded role IDs satisfy the membership-role foreign key.
/// </summary>
[Trait("Category", "Integration")]
public class MembershipRepositoryTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    private IMembershipRepository Repository => ScopedServices.GetRequiredService<IMembershipRepository>();

    private async Task<Guid> SeededRoleIdAsync(string roleName)
    {
        RoleManager<WallowRole> roleManager = ScopedServices.GetRequiredService<RoleManager<WallowRole>>();
        WallowRole? role = await roleManager.FindByNameAsync(roleName);
        role.Should().NotBeNull();
        return role!.Id;
    }

    private void SetAmbientTenant(Guid tenantId)
    {
        IdentityDbContext context = ScopedServices.GetRequiredService<IdentityDbContext>();
        context.SetTenant(TenantId.Create(tenantId));
    }

    [Fact]
    public async Task CountActiveByOrganizationAsync_CountsOnlyRequestedActiveMembershipsAcrossTenants()
    {
        Guid roleId = await SeededRoleIdAsync("user");
        TenantId first = AddTestTenant();
        TenantId second = AddTestTenant();
        TenantId excluded = AddTestTenant();
        Repository.Add(Membership.Enroll(AddTestPerson(), first, roleId, TimeProvider.System));
        Repository.Add(Membership.Enroll(AddTestPerson(), first, roleId, TimeProvider.System));
        Repository.Add(Membership.RequestAccess(AddTestPerson(), first, TimeProvider.System));
        Repository.Add(Membership.Enroll(AddTestPerson(), second, roleId, TimeProvider.System));
        Repository.Add(Membership.Enroll(AddTestPerson(), excluded, roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        SetAmbientTenant(excluded.Value);
        IReadOnlyDictionary<Guid, int> counts = await Repository.CountActiveByOrganizationAsync(
            [first.Value, second.Value, first.Value, Guid.NewGuid()], TestContext.Current.CancellationToken);

        counts.Should().HaveCount(2);
        counts[first.Value].Should().Be(2);
        counts[second.Value].Should().Be(1);
    }

    [Fact]
    public async Task GetAsync_ResolvesAMembership_WhileTheAmbientTenantIsADifferentOrganization()
    {
        Guid userId = AddTestPerson();
        TenantId homeOrg = AddTestTenant();
        TenantId otherOrg = AddTestTenant();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, homeOrg, roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        SetAmbientTenant(otherOrg.Value);
        Membership? found = await Repository.GetAsync(userId, homeOrg.Value, TestContext.Current.CancellationToken);

        found.Should().NotBeNull();
        found!.TenantId.Should().Be(homeOrg);
        found.RoleIds.Should().Equal([roleId]);
    }

    [Fact]
    public async Task GetAsync_ReturnsNull_ForAnOrganizationTheUserDoesNotBelongTo()
    {
        Guid userId = AddTestPerson();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, AddTestTenant(), roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        Membership? found = await Repository.GetAsync(userId, Guid.NewGuid(), TestContext.Current.CancellationToken);

        found.Should().BeNull();
    }

    [Fact]
    public async Task GetForUserAsync_SpansOrganizations()
    {
        Guid userId = AddTestPerson();
        TenantId first = AddTestTenant();
        TenantId second = AddTestTenant();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, first, roleId, TimeProvider.System));
        Repository.Add(Membership.RequestAccess(userId, second, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        SetAmbientTenant(Guid.NewGuid());
        IReadOnlyList<Membership> memberships = await Repository.GetForUserAsync(userId, TestContext.Current.CancellationToken);

        memberships.Select(m => m.TenantId).Should().BeEquivalentTo([first, second]);
    }

    [Fact]
    public async Task GetForOrganizationAsync_FiltersByStatus()
    {
        TenantId orgId = AddTestTenant();
        Guid activeUserId = AddTestPerson();
        Guid pendingUserId = AddTestPerson();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(activeUserId, orgId, roleId, TimeProvider.System));
        Repository.Add(Membership.RequestAccess(pendingUserId, orgId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        IReadOnlyList<Membership> all = await Repository.GetForOrganizationAsync(orgId.Value, ct: TestContext.Current.CancellationToken);
        IReadOnlyList<Membership> pending =
            await Repository.GetForOrganizationAsync(orgId.Value, MembershipStatus.Pending, TestContext.Current.CancellationToken);

        all.Select(m => m.UserId).Should().BeEquivalentTo([activeUserId, pendingUserId]);
        pending.Select(m => m.UserId).Should().Equal([pendingUserId]);
    }

    [Fact]
    public async Task Remove_DeletesTheMembershipAndItsRoleRows()
    {
        Guid userId = AddTestPerson();
        TenantId orgId = AddTestTenant();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, orgId, roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        Membership? membership = await Repository.GetAsync(userId, orgId.Value, TestContext.Current.CancellationToken);
        Repository.Remove(membership!);
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await Repository.GetAsync(userId, orgId.Value, TestContext.Current.CancellationToken)).Should().BeNull();
    }
}
