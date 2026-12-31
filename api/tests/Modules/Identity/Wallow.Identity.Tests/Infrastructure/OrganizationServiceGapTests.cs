using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Identity.Application.DTOs;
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

public sealed class OrganizationServiceGapTests : IDisposable
{
    private readonly IOrganizationRepository _orgRepo;
    private readonly IdentityDbContext _dbContext;
    private readonly IMessageBus _messageBus;
    private readonly OrganizationService _sut;
    private readonly Guid _tenantId = Guid.NewGuid();

    public OrganizationServiceGapTests()
    {
        TenantContext tc = new(); tc.SetTenant(new TenantId(_tenantId));
        DbContextOptions<IdentityDbContext> opts = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        IDataProtectionProvider dp = DataProtectionProvider.Create("test");
        _dbContext = new IdentityDbContext(opts, dp);
        _dbContext.SetTenant(new TenantId(_tenantId));
        _orgRepo = Substitute.For<IOrganizationRepository>();
        _messageBus = Substitute.For<IMessageBus>();
        _sut = new OrganizationService(Substitute.For<IIdentityMailIssuer>(), _orgRepo, new MembershipRepository(_dbContext), _dbContext, Substitute.For<IAccessRevoker>(), Substitute.For<IOrganizationAdminEmailResolver>(), new UnguardedLastOwnerGuard(), Substitute.For<IRegisteredClientRepository>(), Substitute.For<OpenIddict.Abstractions.IOpenIddictApplicationManager>(), _messageBus, Substitute.For<Wolverine.EntityFrameworkCore.IDbContextOutbox>(), TimeProvider.System, NullLogger<OrganizationService>.Instance);
    }

    public void Dispose() { _dbContext.Dispose(); }

    [Fact]
    public async Task ArchiveAsync_Archives()
    {
        Guid actorId = Guid.NewGuid();
        Organization org = Organization.Create(new TenantId(_tenantId), "AO", "ao", Guid.NewGuid(), TimeProvider.System);
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns(org);
        await _sut.ArchiveAsync(Guid.NewGuid(), actorId, TestContext.Current.CancellationToken);
        await _orgRepo.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _messageBus.Received(1).PublishAsync(Arg.Is<OrganizationArchivedEvent>(e => e.ArchivedBy == actorId));
    }

    [Fact]
    public async Task ArchiveAsync_NotFound_Throws()
    {
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns((Organization?)null);
        Func<Task> act = () => _sut.ArchiveAsync(Guid.NewGuid(), Guid.NewGuid());
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ReactivateAsync_Reactivates()
    {
        Guid actorId = Guid.NewGuid();
        Organization org = Organization.Create(new TenantId(_tenantId), "RO", "ro", Guid.NewGuid(), TimeProvider.System);
        org.Archive(Guid.NewGuid(), TimeProvider.System);
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns(org);
        await _sut.ReactivateAsync(Guid.NewGuid(), actorId, TestContext.Current.CancellationToken);
        await _messageBus.Received(1).PublishAsync(Arg.Is<OrganizationReactivatedEvent>(e => e.ReactivatedBy == actorId));
    }

    [Fact]
    public async Task ReactivateAsync_NotFound_Throws()
    {
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns((Organization?)null);
        Func<Task> act = () => _sut.ReactivateAsync(Guid.NewGuid(), Guid.NewGuid());
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // Deletion guards are tested here; relational cascade execution is covered by integration tests.

    [Fact]
    public async Task DeleteAsync_NameMismatch_ThrowsAndPublishesNothing()
    {
        Organization org = Organization.Create(new TenantId(_tenantId), "DM", "dm", Guid.NewGuid(), TimeProvider.System);
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns(org);
        Func<Task> act = () => _sut.DeleteAsync(org.Id.Value, "dm", Guid.NewGuid(), byPlatformOperator: false);
        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("Identity.OrganizationNameMismatch");
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<OrganizationDeletedEvent>());
    }

    [Fact]
    public async Task DeleteAsync_PlatformSuspended_RefusesEveryoneButTheOperator()
    {
        Organization org = Organization.Create(new TenantId(_tenantId), "DM", "dm", Guid.NewGuid(), TimeProvider.System);
        org.SuspendByPlatform("Under investigation", Guid.NewGuid(), TimeProvider.System);
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns(org);
        Func<Task> act = () => _sut.DeleteAsync(org.Id.Value, "DM", Guid.NewGuid(), byPlatformOperator: false);
        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("Identity.OrganizationSuspendedByPlatform");
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<OrganizationDeletedEvent>());
    }

    [Fact]
    public async Task DeleteAsync_NotFound_Throws()
    {
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns((Organization?)null);
        Func<Task> act = () => _sut.DeleteAsync(Guid.NewGuid(), "x", Guid.NewGuid(), byPlatformOperator: false);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GetSettings_Exists_ReturnsDto()
    {
        Guid oid = Guid.NewGuid();
        OrganizationSettings s = OrganizationSettings.Create(OrganizationId.Create(oid), new TenantId(_tenantId), true, false, 14, Guid.Empty, TimeProvider.System);
        _dbContext.OrganizationSettings.Add(s); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        OrganizationSettingsDto? r = await _sut.GetSettingsAsync(oid, TestContext.Current.CancellationToken);
        r.Should().NotBeNull(); r!.RequireMfa.Should().BeTrue(); r.MfaGracePeriodDays.Should().Be(14);
    }

    [Fact]
    public async Task GetSettings_None_ReturnsNull()
    {
        (await _sut.GetSettingsAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task UpdateSettings_Updates()
    {
        Guid oid = Guid.NewGuid();
        OrganizationSettings s = OrganizationSettings.Create(OrganizationId.Create(oid), new TenantId(_tenantId), false, true, 7, Guid.Empty, TimeProvider.System);
        _dbContext.OrganizationSettings.Add(s); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        await _sut.UpdateSettingsAsync(oid, true, false, 30, Guid.NewGuid(), TestContext.Current.CancellationToken);
        await _messageBus.Received(1).PublishAsync(Arg.Is<OrganizationSettingsUpdatedEvent>(e => e.RequireMfa && e.MfaGracePeriodDays == 30));
    }

    [Fact]
    public async Task UpdateSettings_None_CreatesSettings()
    {
        Guid oid = Guid.NewGuid();
        Guid actorId = Guid.NewGuid();
        await _sut.UpdateSettingsAsync(oid, true, false, 7, actorId, TestContext.Current.CancellationToken);
        await _messageBus.Received(1).PublishAsync(Arg.Is<OrganizationSettingsUpdatedEvent>(e => e.RequireMfa && e.MfaGracePeriodDays == 7));
    }

    [Fact]
    public async Task UpdateEnrollment_Updates()
    {
        Guid oid = Guid.NewGuid();
        OrganizationSettings s = OrganizationSettings.Create(OrganizationId.Create(oid), new TenantId(_tenantId), false, true, 7, Guid.Empty, TimeProvider.System);
        _dbContext.OrganizationSettings.Add(s); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _sut.UpdateEnrollmentAsync(oid, EnrollmentPolicy.Open, "join@acme.test", null, Guid.NewGuid(), TestContext.Current.CancellationToken);

        OrganizationSettingsDto? r = await _sut.GetSettingsAsync(oid, TestContext.Current.CancellationToken);
        r!.EnrollmentPolicy.Should().Be(EnrollmentPolicy.Open);
        r.AccessRequestEmail.Should().Be("join@acme.test");
        r.AllowPasswordlessLogin.Should().BeTrue();
    }

    // Read newly created settings under the organization tenant.
    [Fact]
    public async Task UpdateEnrollment_None_CreatesSettings()
    {
        await _sut.UpdateEnrollmentAsync(_tenantId, EnrollmentPolicy.RequestApproval, null, null, Guid.NewGuid(), TestContext.Current.CancellationToken);

        OrganizationSettingsDto? r = await _sut.GetSettingsAsync(_tenantId, TestContext.Current.CancellationToken);
        r!.EnrollmentPolicy.Should().Be(EnrollmentPolicy.RequestApproval);
    }

    [Fact]
    public async Task UpdateEnrollment_WithKnownRole_StoresIt()
    {
        Guid oid = _tenantId;
        Guid roleId = Guid.NewGuid();
        _dbContext.Roles.Add(new WallowRole { Id = roleId, Name = "member", NormalizedName = "MEMBER" });
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        await _sut.UpdateEnrollmentAsync(oid, EnrollmentPolicy.Open, null, roleId, Guid.NewGuid(), TestContext.Current.CancellationToken);

        (await _sut.GetSettingsAsync(oid, TestContext.Current.CancellationToken))!.DefaultRoleId.Should().Be(roleId);
    }

    [Fact]
    public async Task UpdateEnrollment_WithUnknownRole_Throws()
    {
        Func<Task> act = () => _sut.UpdateEnrollmentAsync(Guid.NewGuid(), EnrollmentPolicy.Open, null, Guid.NewGuid(), Guid.NewGuid());

        await act.Should().ThrowAsync<BusinessRuleException>();
    }

    [Fact]
    public async Task GetBranding_Exists_Returns()
    {
        Guid oid = Guid.NewGuid();
        OrganizationBranding b = OrganizationBranding.Create(OrganizationId.Create(oid), new TenantId(_tenantId), "https://l.png", "#F00", "#0F0", Guid.Empty, TimeProvider.System);
        _dbContext.OrganizationBrandings.Add(b); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        OrganizationBrandingDto? r = await _sut.GetBrandingAsync(oid, TestContext.Current.CancellationToken);
        r.Should().NotBeNull(); r!.LogoUrl.Should().Be("https://l.png");
    }

    [Fact]
    public async Task GetBranding_None_ReturnsNull()
    {
        (await _sut.GetBrandingAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task UpdateBranding_New_Creates()
    {
        OrganizationBrandingDto r = await _sut.UpdateBrandingAsync(Guid.NewGuid(), "D", "https://n.png", "#AAA", Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.LogoUrl.Should().Be("https://n.png");
    }

    [Fact]
    public async Task UpdateBranding_Existing_Updates()
    {
        Guid oid = Guid.NewGuid();
        OrganizationBranding b = OrganizationBranding.Create(OrganizationId.Create(oid), new TenantId(_tenantId), "https://o.png", "#000", "#FFF", Guid.Empty, TimeProvider.System);
        _dbContext.OrganizationBrandings.Add(b); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        OrganizationBrandingDto r = await _sut.UpdateBrandingAsync(oid, null, "https://u.png", "#111", Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.LogoUrl.Should().Be("https://u.png");
    }

    [Fact]
    public async Task UploadBrandingLogo_ReturnsPath()
    {
        Guid oid = Guid.NewGuid();
        string r = await _sut.UploadBrandingLogoAsync(oid, Stream.Null, "l.png", "image/png", Guid.NewGuid(), TestContext.Current.CancellationToken);
        r.Should().Contain(oid.ToString()); r.Should().Contain("l.png");
    }

    [Fact]
    public async Task GetMembers_WithMembers_ReturnsDtos()
    {
        Guid uid = Guid.NewGuid();
        WallowUser user = WallowUser.Create("T", "M", "m@t.com", TimeProvider.System);
        typeof(WallowUser).GetProperty("Id")!.SetValue(user, uid);
        _dbContext.Users.Add(user); await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        Organization org = Organization.Create(new TenantId(_tenantId), "MO", "mo", Guid.NewGuid(), TimeProvider.System);
        _dbContext.Memberships.Add(Membership.Enroll(uid, org.Id, Guid.NewGuid(), TimeProvider.System));
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        _orgRepo.GetByIdAsync(Arg.Any<OrganizationId>(), Arg.Any<CancellationToken>()).Returns(org);
        IReadOnlyList<UserDto> r = await _sut.GetMembersAsync(org.Id.Value, TestContext.Current.CancellationToken);
        r.Should().HaveCount(1); r[0].Email.Should().Be("m@t.com");
    }
}
