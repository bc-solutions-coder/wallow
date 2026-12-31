using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Infrastructure.Repositories;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class InvitationServiceTests : IDisposable
{
    private readonly IIdentityMailIssuer _mail = Substitute.For<IIdentityMailIssuer>();
    private readonly IInvitationRepository _invRepo;
    private readonly IMessageBus _messageBus;
    private readonly IdentityDbContext _dbContext;
    private readonly MembershipRepository _memberships;
    private readonly InvitationService _sut;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly FakeTimeProvider _tp;

    public InvitationServiceTests()
    {
        _invRepo = Substitute.For<IInvitationRepository>();
        _messageBus = Substitute.For<IMessageBus>();
        _tp = new FakeTimeProvider(DateTimeOffset.UtcNow);
        TenantContext tc = new(); tc.SetTenant(new TenantId(_tenantId));
        DbContextOptions<IdentityDbContext> opts = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        IDataProtectionProvider dp = DataProtectionProvider.Create("test");
        _dbContext = new IdentityDbContext(opts, dp);
        _dbContext.SetTenant(new TenantId(_tenantId));
        _memberships = new MembershipRepository(_dbContext);

        // Persist membership changes through the same context when the invitation substitute saves.
        _invRepo.When(r => r.SaveChangesAsync(Arg.Any<CancellationToken>()))
            .Do(_ => _dbContext.SaveChanges());

        // Use the real role resolver so tests observe the seeded baseline role.
        _sut = new InvitationService(
            _mail,
            _invRepo, _memberships, _messageBus, _tp, tc, new DefaultMemberRoleResolver(_dbContext), _dbContext);
    }

    public void Dispose() { _dbContext.Dispose(); }

    /// <summary>
    /// Seeds the user read during invitation acceptance, with email confirmation enabled by default.
    /// </summary>
    private async Task<Guid> SeedUserAsync(string email, bool emailConfirmed = true)
    {
        WallowUser user = WallowUser.Create("Invited", "Person", email, _tp);
        user.NormalizedEmail = email.ToUpperInvariant();
        user.NormalizedUserName = email.ToUpperInvariant();
        user.EmailConfirmed = emailConfirmed;
        _dbContext.Users.Add(user);
        await _dbContext.SaveChangesAsync();
        return user.Id;
    }

    private async Task<Guid> SeedMemberRoleAsync()
    {
        WallowRole role = new() { Id = Guid.NewGuid(), Name = "user", NormalizedName = "USER" };
        _dbContext.Roles.Add(role);
        await _dbContext.SaveChangesAsync();
        return role.Id;
    }

    private Invitation SeedInvitation(string email, DateTimeOffset? expiresAt = null)
    {
        Invitation invitation = Invitation.Create(
            new TenantId(_tenantId), email, expiresAt ?? _tp.GetUtcNow().AddDays(7), Guid.NewGuid(), _tp);
        _invRepo.GetByTokenAsync(invitation.Token, Arg.Any<CancellationToken>()).Returns(invitation);
        return invitation;
    }

    [Fact]
    public async Task CreateInvitation_PersistsAndPublishes()
    {
        Invitation r = await _sut.CreateInvitationAsync("i@t.com", Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.Email.Should().Be("i@t.com");
        r.TenantId.Value.Should().Be(_tenantId);
        r.Token.Should().NotBeNullOrEmpty();
        _invRepo.Received(1).Add(Arg.Any<Invitation>());
        _mail.AssertPublished<InvitationCreatedEvent>(_messageBus);
        await _messageBus.Received(1).PublishAsync(Arg.Is<InvitationCreatedEvent>(e => e.Email == "i@t.com"));
    }

    [Fact]
    public async Task RevokeInvitation_WhenExists_Revokes()
    {
        Invitation inv = Invitation.Create(new TenantId(_tenantId), "r@t.com", DateTimeOffset.UtcNow.AddDays(7), Guid.NewGuid(), TimeProvider.System);
        _invRepo.GetByIdAsync(Arg.Any<InvitationId>(), Arg.Any<CancellationToken>()).Returns(inv);
        await _sut.RevokeInvitationAsync(inv.Id.Value, Guid.NewGuid(), TestContext.Current.CancellationToken);
        await _invRepo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RevokeInvitation_NotFound_Throws()
    {
        _invRepo.GetByIdAsync(Arg.Any<InvitationId>(), Arg.Any<CancellationToken>()).Returns((Invitation?)null);
        Func<Task> act = () => _sut.RevokeInvitationAsync(Guid.NewGuid(), Guid.NewGuid());
        await act.Should().ThrowAsync<EntityNotFoundException>();
    }

    [Fact]
    public async Task GetByToken_Delegates()
    {
        Invitation inv = Invitation.Create(new TenantId(_tenantId), "g@t.com", DateTimeOffset.UtcNow.AddDays(7), Guid.NewGuid(), TimeProvider.System);
        _invRepo.GetByTokenAsync("tk", Arg.Any<CancellationToken>()).Returns(inv);
        Invitation? r = await _sut.GetInvitationByTokenAsync("tk", TestContext.Current.CancellationToken);
        r.Should().NotBeNull();
    }

    [Fact]
    public async Task AcceptInvitation_EnrollsTheInvitedUserInTheInvitingOrganization()
    {
        Guid roleId = await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com");
        Invitation inv = SeedInvitation("a@t.com");

        await _sut.AcceptInvitationAsync(inv.Token, userId, TestContext.Current.CancellationToken);

        inv.Status.Should().Be(InvitationStatus.Accepted);
        Membership? membership = await _memberships.GetAsync(userId, _tenantId, TestContext.Current.CancellationToken);
        membership.Should().NotBeNull();
        membership!.Status.Should().Be(MembershipStatus.Active);
        membership.RoleIds.Should().ContainSingle().Which.Should().Be(roleId);
        _mail.AssertPublished<OrganizationMemberAddedEvent>(_messageBus);
        await _messageBus.Received(1).PublishAsync(Arg.Any<OrganizationMemberAddedEvent>());
    }

    /// <summary>
    /// Requires the accepting user to own the invited email address.
    /// </summary>
    [Fact]
    public async Task AcceptInvitation_ByAnotherEmail_IsRefusedAndGrantsNothing()
    {
        await SeedMemberRoleAsync();
        Guid intruderId = await SeedUserAsync("intruder@t.com");
        Invitation inv = SeedInvitation("invited@t.com");

        Func<Task> act = () => _sut.AcceptInvitationAsync(inv.Token, intruderId);

        await act.Should().ThrowAsync<BusinessRuleException>();
        inv.Status.Should().Be(InvitationStatus.Pending);
        (await _memberships.GetAsync(intruderId, _tenantId, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task AcceptInvitation_FromAnUnverifiedEmail_IsRefusedAndGrantsNothing()
    {
        await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com", emailConfirmed: false);
        Invitation inv = SeedInvitation("a@t.com");

        Func<Task> act = () => _sut.AcceptInvitationAsync(inv.Token, userId);

        await act.Should().ThrowAsync<BusinessRuleException>();
        (await _memberships.GetAsync(userId, _tenantId, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    /// <summary>
    /// Accepts email addresses that differ only in case.
    /// </summary>
    [Fact]
    public async Task AcceptInvitation_WhenTheEmailDiffersOnlyInCase_Succeeds()
    {
        await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com");
        Invitation inv = SeedInvitation("A@T.CoM");

        await _sut.AcceptInvitationAsync(inv.Token, userId, TestContext.Current.CancellationToken);

        (await _memberships.GetAsync(userId, _tenantId, TestContext.Current.CancellationToken)).Should().NotBeNull();
    }

    /// <summary>
    /// Rejects an expired invitation even while its stored status is Pending.
    /// </summary>
    [Fact]
    public async Task AcceptInvitation_PastItsExpiry_IsRefusedAndSettlesTheInvitation()
    {
        await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com");
        Invitation inv = SeedInvitation("a@t.com", _tp.GetUtcNow().AddDays(1));

        _tp.Advance(TimeSpan.FromDays(2));

        Func<Task> act = () => _sut.AcceptInvitationAsync(inv.Token, userId);

        await act.Should().ThrowAsync<BusinessRuleException>();
        inv.Status.Should().Be(InvitationStatus.Expired);
        (await _memberships.GetAsync(userId, _tenantId, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    /// <summary>
    /// Acceptance activates an existing pending membership for the organization.
    /// </summary>
    [Fact]
    public async Task AcceptInvitation_ClosesAPendingAccessRequestForTheSameOrganization()
    {
        Guid roleId = await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com");
        _dbContext.Memberships.Add(Membership.RequestAccess(userId, OrganizationId.Create(_tenantId), _tp));
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        Invitation inv = SeedInvitation("a@t.com");

        await _sut.AcceptInvitationAsync(inv.Token, userId, TestContext.Current.CancellationToken);

        Membership? membership = await _memberships.GetAsync(userId, _tenantId, TestContext.Current.CancellationToken);
        membership!.Status.Should().Be(MembershipStatus.Active);
        membership.RoleIds.Should().ContainSingle().Which.Should().Be(roleId);
    }

    [Fact]
    public async Task AcceptInvitation_ByAnExistingActiveMember_AddsNoSecondMembership()
    {
        Guid roleId = await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com");
        _dbContext.Memberships.Add(Membership.Enroll(userId, OrganizationId.Create(_tenantId), roleId, _tp));
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        Invitation inv = SeedInvitation("a@t.com");

        await _sut.AcceptInvitationAsync(inv.Token, userId, TestContext.Current.CancellationToken);

        inv.Status.Should().Be(InvitationStatus.Accepted);
        _dbContext.Memberships.IgnoreQueryFilters().Count(m => m.UserId == userId).Should().Be(1);
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<OrganizationMemberAddedEvent>());
    }

    [Fact]
    public async Task AcceptInvitation_ByASuspendedMember_IsRefused()
    {
        Guid roleId = await SeedMemberRoleAsync();
        Guid userId = await SeedUserAsync("a@t.com");
        Membership suspended = Membership.Enroll(userId, OrganizationId.Create(_tenantId), roleId, _tp);
        suspended.Suspend(Guid.NewGuid(), _tp);
        _dbContext.Memberships.Add(suspended);
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        Invitation inv = SeedInvitation("a@t.com");

        Func<Task> act = () => _sut.AcceptInvitationAsync(inv.Token, userId);

        await act.Should().ThrowAsync<BusinessRuleException>();
    }

    [Fact]
    public async Task AcceptInvitation_NotFound_Throws()
    {
        _invRepo.GetByTokenAsync("bad", Arg.Any<CancellationToken>()).Returns((Invitation?)null);
        Func<Task> act = () => _sut.AcceptInvitationAsync("bad", Guid.NewGuid());
        await act.Should().ThrowAsync<EntityNotFoundException>();
    }

    [Fact]
    public async Task CleanupExpired_MarksExpired()
    {
        Invitation expired = Invitation.Create(new TenantId(_tenantId), "e@t.com", _tp.GetUtcNow().AddDays(-1), Guid.NewGuid(), _tp);
        _dbContext.Invitations.Add(expired); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        await _sut.CleanupExpiredAsync(TestContext.Current.CancellationToken);
        Invitation? r = await _dbContext.Invitations.AsTracking().FirstOrDefaultAsync(i => i.Id == expired.Id, cancellationToken: TestContext.Current.CancellationToken);
        r!.Status.Should().Be(InvitationStatus.Expired);
    }

    /// <summary>
    /// Checks expiration cleanup without a resolved tenant.
    /// </summary>
    [Fact]
    public async Task CleanupExpired_MarksExpired_WhenNoTenantIsResolved()
    {
        Invitation expired = Invitation.Create(new TenantId(_tenantId), "e@t.com", _tp.GetUtcNow().AddDays(-1), Guid.NewGuid(), _tp);
        _dbContext.Invitations.Add(expired); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        _dbContext.SetTenant(default);
        await _sut.CleanupExpiredAsync(TestContext.Current.CancellationToken);

        _dbContext.SetTenant(new TenantId(_tenantId));
        Invitation? r = await _dbContext.Invitations.AsTracking().FirstOrDefaultAsync(i => i.Id == expired.Id, cancellationToken: TestContext.Current.CancellationToken);
        r!.Status.Should().Be(InvitationStatus.Expired);
    }

    [Fact]
    public async Task CleanupExpired_DoesNotMarkValid()
    {
        Invitation valid = Invitation.Create(new TenantId(_tenantId), "v@t.com", _tp.GetUtcNow().AddDays(7), Guid.NewGuid(), _tp);
        _dbContext.Invitations.Add(valid); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        await _sut.CleanupExpiredAsync(TestContext.Current.CancellationToken);
        Invitation? r = await _dbContext.Invitations.AsTracking().FirstOrDefaultAsync(i => i.Id == valid.Id, cancellationToken: TestContext.Current.CancellationToken);
        r!.Status.Should().Be(InvitationStatus.Pending);
    }
}
