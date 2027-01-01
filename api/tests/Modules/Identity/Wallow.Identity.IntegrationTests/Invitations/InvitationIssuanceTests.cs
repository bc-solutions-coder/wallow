using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Identity.IntegrationTests.Invitations;

/// <summary>
/// Checks that repeated invitation requests refresh one outstanding invitation,
/// and that invitations for existing members are refused.
/// </summary>
[Trait("Category", "Integration")]
public class InvitationIssuanceTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    private IdentityDbContext DbContext => ScopedServices.GetRequiredService<IdentityDbContext>();

    private IMembershipRepository Memberships => ScopedServices.GetRequiredService<IMembershipRepository>();

    [Fact]
    public async Task InvitingTheSameAddressTwice_LeavesOneLiveToken()
    {
        Guid organizationId = Guid.NewGuid();
        string email = $"invited-{Guid.NewGuid():N}@wallow.dev";
        AuthenticateAsAdminOf(organizationId);

        string firstToken = await InviteAsync(email, HttpStatusCode.Created);
        string secondToken = await InviteAsync(email.ToUpperInvariant(), HttpStatusCode.Created);

        // A renewal must revoke the old mailed link, even for a case-only address change.
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient anonymous = Factory.CreateClient();
        using HttpResponseMessage previous = await anonymous.GetAsync($"/identity/invitations/verify/{firstToken}", ct);
        using HttpResponseMessage current = await anonymous.GetAsync($"/identity/invitations/verify/{secondToken}", ct);
        previous.StatusCode.Should().Be(HttpStatusCode.NotFound);
        current.StatusCode.Should().Be(HttpStatusCode.OK);

        List<Invitation> issued = await DbContext.Invitations
            .IgnoreQueryFilters()
            .Where(i => i.TenantId == TenantId.Create(organizationId))
            .ToListAsync(cancellationToken: TestContext.Current.CancellationToken);

        issued.Should().ContainSingle();
    }

    [Fact]
    public async Task ReInviting_PushesTheExpiryOut()
    {
        Guid organizationId = Guid.NewGuid();
        string email = $"invited-{Guid.NewGuid():N}@wallow.dev";
        AuthenticateAsAdminOf(organizationId);

        string token = await InviteAsync(email, HttpStatusCode.Created);
        IInvitationRepository invitations = ScopedServices.GetRequiredService<IInvitationRepository>();
        CancellationToken ct = TestContext.Current.CancellationToken;
        Invitation? first = await invitations.GetByTokenAsync(token, ct);
        first.Should().NotBeNull();
        DbContext.ChangeTracker.Clear();

        string renewedToken = await InviteAsync(email, HttpStatusCode.Created);

        Invitation? renewed = await invitations.GetByTokenAsync(renewedToken, ct);
        renewed.Should().NotBeNull();
        renewed!.Id.Should().Be(first!.Id);
        renewed.ExpiresAt.Should().BeOnOrAfter(first.ExpiresAt);
    }

    [Fact]
    public async Task InvitingAnActiveMember_IsRefused()
    {
        Guid organizationId = Guid.NewGuid();
        string email = $"member-{Guid.NewGuid():N}@wallow.dev";
        await EnrollAsync(email, organizationId);
        AuthenticateAsAdminOf(organizationId);

        await InviteAsync(email, HttpStatusCode.UnprocessableEntity);

        bool any = await DbContext.Invitations
            .IgnoreQueryFilters()
            .AnyAsync(i => i.TenantId == TenantId.Create(organizationId), cancellationToken: TestContext.Current.CancellationToken);

        any.Should().BeFalse();
    }

    [Fact]
    public async Task InvitingSomeoneWhoBelongsToADifferentOrganization_IsAllowed()
    {
        string email = $"member-{Guid.NewGuid():N}@wallow.dev";
        await EnrollAsync(email, Guid.NewGuid());
        AuthenticateAsAdminOf(Guid.NewGuid());

        await InviteAsync(email, HttpStatusCode.Created);
    }

    private void AuthenticateAsAdminOf(Guid organizationId)
    {
        SetTestUser(TestConstants.AdminUserId.ToString(), "admin");
        SetTestTenant(organizationId);
    }

    private async Task<string> InviteAsync(string email, HttpStatusCode expected)
    {
        HttpResponseMessage response = await Client.PostAsJsonAsync("/identity/invitations", new { email });
        response.StatusCode.Should().Be(expected);

        if (expected != HttpStatusCode.Created)
        {
            return string.Empty;
        }

        string location = response.Headers.Location!.ToString();
        return location[(location.LastIndexOf('/') + 1)..];
    }

    private async Task EnrollAsync(string email, Guid organizationId)
    {
        UserManager<WallowUser> userManager = ScopedServices.GetRequiredService<UserManager<WallowUser>>();
        WallowUser user = WallowUser.Create("Sitting", "Member", email, TimeProvider.System);
        user.EmailConfirmed = true;
        (await userManager.CreateAsync(user)).Succeeded.Should().BeTrue();

        RoleManager<WallowRole> roleManager = ScopedServices.GetRequiredService<RoleManager<WallowRole>>();
        WallowRole? role = await roleManager.FindByNameAsync("user");

        Memberships.Add(Membership.Enroll(
            user.Id, OrganizationId.Create(organizationId), role!.Id, TimeProvider.System));

        await Memberships.SaveChangesAsync();
    }
}
