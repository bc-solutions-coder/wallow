using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Identity;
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
        OrganizationId first = OrganizationId.New();
        OrganizationId second = OrganizationId.New();
        OrganizationId excluded = OrganizationId.New();
        Repository.Add(Membership.Enroll(Guid.NewGuid(), first, roleId, TimeProvider.System));
        Repository.Add(Membership.Enroll(Guid.NewGuid(), first, roleId, TimeProvider.System));
        Repository.Add(Membership.RequestAccess(Guid.NewGuid(), first, TimeProvider.System));
        Repository.Add(Membership.Enroll(Guid.NewGuid(), second, roleId, TimeProvider.System));
        Repository.Add(Membership.Enroll(Guid.NewGuid(), excluded, roleId, TimeProvider.System));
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
        Guid userId = Guid.NewGuid();
        OrganizationId homeOrg = OrganizationId.New();
        OrganizationId otherOrg = OrganizationId.New();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, homeOrg, roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        SetAmbientTenant(otherOrg.Value);
        Membership? found = await Repository.GetAsync(userId, homeOrg.Value, TestContext.Current.CancellationToken);

        found.Should().NotBeNull();
        found!.OrganizationId.Should().Be(homeOrg);
        found.RoleIds.Should().Equal([roleId]);
    }

    [Fact]
    public async Task GetAsync_ReturnsNull_ForAnOrganizationTheUserDoesNotBelongTo()
    {
        Guid userId = Guid.NewGuid();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, OrganizationId.New(), roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        Membership? found = await Repository.GetAsync(userId, Guid.NewGuid(), TestContext.Current.CancellationToken);

        found.Should().BeNull();
    }

    [Fact]
    public async Task GetForUserAsync_SpansOrganizations()
    {
        Guid userId = Guid.NewGuid();
        OrganizationId first = OrganizationId.New();
        OrganizationId second = OrganizationId.New();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, first, roleId, TimeProvider.System));
        Repository.Add(Membership.RequestAccess(userId, second, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        SetAmbientTenant(Guid.NewGuid());
        IReadOnlyList<Membership> memberships = await Repository.GetForUserAsync(userId, TestContext.Current.CancellationToken);

        memberships.Select(m => m.OrganizationId).Should().BeEquivalentTo([first, second]);
    }

    [Fact]
    public async Task GetForOrganizationAsync_FiltersByStatus()
    {
        OrganizationId orgId = OrganizationId.New();
        Guid activeUserId = Guid.NewGuid();
        Guid pendingUserId = Guid.NewGuid();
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
        Guid userId = Guid.NewGuid();
        OrganizationId orgId = OrganizationId.New();
        Guid roleId = await SeededRoleIdAsync("user");

        Repository.Add(Membership.Enroll(userId, orgId, roleId, TimeProvider.System));
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        Membership? membership = await Repository.GetAsync(userId, orgId.Value, TestContext.Current.CancellationToken);
        Repository.Remove(membership!);
        await Repository.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await Repository.GetAsync(userId, orgId.Value, TestContext.Current.CancellationToken)).Should().BeNull();
    }
}
