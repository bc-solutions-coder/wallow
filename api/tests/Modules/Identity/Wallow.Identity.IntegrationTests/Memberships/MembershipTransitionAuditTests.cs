using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Infrastructure.Core.Auditing;
using Wallow.Tests.Common.Factories;
using Wolverine;
using Wolverine.Tracking;

namespace Wallow.Identity.IntegrationTests.Memberships;

/// <summary>
/// Checks persisted audit actors for approval, denial, suspension, reinstatement, and leaving.
/// Wait for the buffered consumer, including its first dynamic compilation, before reading the audit row.
/// </summary>
[Trait("Category", "Integration")]
public class MembershipTransitionAuditTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task ApproveAsync_AuditsWhoLetThePersonIn()
    {
        (Guid orgId, Guid userId) = await GivenPendingRequestAsync();
        Guid actorId = Guid.NewGuid();

        await RunTransitionAsync(() => ReviewService.ApproveAsync(orgId, userId, actorId, TestContext.Current.CancellationToken));

        await ThenAuditedAsync("MembershipApproved", orgId, userId, actorId);
    }

    [Fact]
    public async Task DenyAsync_AuditsWhoRefused()
    {
        (Guid orgId, Guid userId) = await GivenPendingRequestAsync();
        Guid actorId = Guid.NewGuid();

        await RunTransitionAsync(() => ReviewService.DenyAsync(orgId, userId, actorId, TestContext.Current.CancellationToken));

        await ThenAuditedAsync("MembershipDenied", orgId, userId, actorId);
    }

    [Fact]
    public async Task SuspendAsync_AuditsWhoTookTheAccessAway()
    {
        (Guid orgId, Guid userId) = await GivenActiveMemberAsync();
        Guid actorId = Guid.NewGuid();

        await RunTransitionAsync(() => ReviewService.SuspendAsync(orgId, userId, actorId, TestContext.Current.CancellationToken));

        await ThenAuditedAsync("MembershipSuspended", orgId, userId, actorId);
    }

    [Fact]
    public async Task ReinstateAsync_AuditsWhoGaveTheAccessBack()
    {
        (Guid orgId, Guid userId) = await GivenActiveMemberAsync();
        Guid actorId = Guid.NewGuid();
        await RunTransitionAsync(() => ReviewService.SuspendAsync(orgId, userId, Guid.NewGuid(), TestContext.Current.CancellationToken));

        await RunTransitionAsync(() => ReviewService.ReinstateAsync(orgId, userId, actorId, TestContext.Current.CancellationToken));

        await ThenAuditedAsync("MembershipReinstated", orgId, userId, actorId);
    }

    /// <summary>
    /// Leaving records the leaver as the audit actor.
    /// </summary>
    [Fact]
    public async Task LeaveAsync_AuditsTheLeaverAsTheirOwnActor()
    {
        (Guid orgId, Guid userId) = await GivenActiveMemberAsync();

        await RunTransitionAsync(() => ReviewService.LeaveAsync(orgId, userId, TestContext.Current.CancellationToken));

        await ThenAuditedAsync("MembershipLeft", orgId, userId, userId);
    }

    private IMembershipReviewService ReviewService =>
        ScopedServices.GetRequiredService<IMembershipReviewService>();

    private async Task<(Guid OrgId, Guid UserId)> GivenPendingRequestAsync()
    {
        (Guid orgId, Guid userId, IdentityDbContext dbContext) = await GivenOrganizationAsync();

        dbContext.Memberships.Add(Membership.RequestAccess(
            userId, OrganizationId.Create(orgId), TimeProvider.System));
        await dbContext.SaveChangesAsync();

        return (orgId, userId);
    }

    private async Task<(Guid OrgId, Guid UserId)> GivenActiveMemberAsync()
    {
        (Guid orgId, Guid userId, IdentityDbContext dbContext) = await GivenOrganizationAsync();

        Guid roleId = await dbContext.Roles.IgnoreQueryFilters().Select(r => r.Id).FirstAsync();
        dbContext.Memberships.Add(Membership.Enroll(
            userId, OrganizationId.Create(orgId), roleId, TimeProvider.System));
        await dbContext.SaveChangesAsync();

        return (orgId, userId);
    }

    private async Task<(Guid OrgId, Guid UserId, IdentityDbContext DbContext)> GivenOrganizationAsync()
    {
        IdentityDbContext dbContext = ScopedServices.GetRequiredService<IdentityDbContext>();

        Organization organization = Organization.Create(
            default,
            $"Audit {Guid.NewGuid():N}",
            $"audit-{Guid.NewGuid():N}",
            Guid.NewGuid(),
            TimeProvider.System);
        dbContext.SetTenant(organization.TenantId);
        dbContext.Organizations.Add(organization);
        WallowUser user = WallowUser.Create("Audit", "Member", $"audit-{Guid.NewGuid():N}@example.test", TimeProvider.System);
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();

        return (organization.Id.Value, user.Id, dbContext);
    }

    private async Task RunTransitionAsync(Func<Task> transition)
    {
        await Factory.Services.TrackActivity()
            // An earlier test can still be draining membership events on this shared host.
            .IgnoreEnvelopesFromBeforeTheSession()
            .Timeout(TimeSpan.FromSeconds(60))
            .ExecuteAndWaitAsync(async Task (IMessageContext _) => await transition());
    }

    private async Task ThenAuditedAsync(string eventType, Guid orgId, Guid userId, Guid actorId)
    {
        using IServiceScope scope = Factory.Services.CreateScope();
        AuthAuditDbContext auditContext = scope.ServiceProvider.GetRequiredService<AuthAuditDbContext>();
        AuthAuditEntry? entry = await auditContext.AuthAuditEntries
            .SingleOrDefaultAsync(e => e.UserId == userId && e.EventType == eventType, TestContext.Current.CancellationToken);

        entry.Should().NotBeNull($"the {eventType} transition should have been audited");
        entry!.ActorId.Should().Be(actorId);
        entry.TenantId.Should().Be(orgId);
    }
}
