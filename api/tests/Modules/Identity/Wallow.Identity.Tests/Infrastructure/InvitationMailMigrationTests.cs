using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using OpenIddict.Abstractions;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Identity.Infrastructure.Repositories;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Fixtures;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Identity.Tests.Infrastructure;

[Trait("Category", "Integration")]
public sealed class InvitationMailMigrationTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>
{
    private const string BeforeDigest = "20261230173609_AddIdentityApiKeys";

    private IdentityDbContext Context() => new(
        new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(postgres.ConnectionString).Options,
        new EphemeralDataProtectionProvider());

    [Fact]
    public async Task ExistingLinksStillWork_DigestsCannotRedeem_ConcurrentAcceptsHaveOneWinner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityDbContext db = Context();
        await db.Database.MigrateAsync(BeforeDigest, ct);
        Guid id = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        string link = Invitation.Create(TenantId.Create(tenant), "guest@example.org",
            DateTimeOffset.UtcNow.AddDays(1), Guid.NewGuid(), TimeProvider.System).Token;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO identity.invitations (id, tenant_id, email, token, status, expires_at, created_at)
            VALUES ({id}, {tenant}, 'guest@example.org', {link}, 'Pending', now() + interval '1 day', now())
            """, ct);

        await db.Database.MigrateAsync(ct);
        string digest = await db.Database.SqlQuery<string>(
            $"SELECT token AS \"Value\" FROM identity.invitations WHERE id={id}").SingleAsync(ct);
        digest.Should().HaveLength(64).And.NotBe(link);
        InvitationRepository invitations = new(db);
        (await invitations.GetByTokenAsync(digest, ct)).Should().BeNull();
        Invitation issued = (await invitations.GetByTokenAsync(link, ct))!;
        issued.Id.Value.Should().Be(id);
        issued.Token.Should().BeEmpty();

        await using IdentityDbContext other = Context();
        Invitation copy = (await new InvitationRepository(other).GetByTokenAsync(link, ct))!;
        issued.Accept(Guid.NewGuid(), TimeProvider.System);
        copy.Accept(Guid.NewGuid(), TimeProvider.System);
        async Task<bool> CommitAsync(IdentityDbContext context)
        {
            try
            {
                await context.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }

        bool[] winners = await Task.WhenAll(CommitAsync(db), CommitAsync(other));
        winners.Count(success => success).Should().Be(1);
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync(BeforeDigest, ct));
        (await db.Database.SqlQuery<string>(
            $"SELECT token AS \"Value\" FROM identity.invitations WHERE id={id}").SingleAsync(ct)).Should().Be(digest);
        await VerifyDeletionSnapshotAsync(ct);
    }

    private async Task VerifyDeletionSnapshotAsync(CancellationToken ct)
    {
        await using IdentityDbContext db = Context();
        WallowUser owner = WallowUser.Create("Owner", "One", "owner@example.org", TimeProvider.System);
        owner.EmailConfirmed = true;
        Organization org = Organization.Create(default, "Snapshot", "snapshot", owner.Id, TimeProvider.System);
        db.SetTenant(org.TenantId);
        WallowRole role = new() { Id = Guid.NewGuid(), Name = "admin", NormalizedName = "ADMIN" };
        Membership membership = Membership.Enroll(owner.Id, org.Id, role.Id, TimeProvider.System);
        membership.MarkOwner(true, owner.Id, TimeProvider.System);
        db.AddRange(owner, org, role, membership);
        await db.SaveChangesAsync(ct);

        IIdentityMailIssuer mail = Substitute.For<IIdentityMailIssuer>();
        IDbContextOutbox outbox = Substitute.For<IDbContextOutbox>();
        OrganizationService service = new(mail, new OrganizationRepository(db), new MembershipRepository(db), db,
            Substitute.For<IAccessRevoker>(), new OrganizationAdminEmailResolver(db), new UnguardedLastOwnerGuard(),
            new RegisteredClientRepository(db), Substitute.For<IOpenIddictApplicationManager>(),
            Substitute.For<IMessageBus>(), outbox, TimeProvider.System, NullLogger<OrganizationService>.Instance);
        await service.DeleteAsync(org.Id.Value, org.Name, owner.Id, true, ct);
        (await db.Memberships.IgnoreQueryFilters().AnyAsync(m => m.OrganizationId == org.Id, ct)).Should().BeFalse();
        OrganizationDeletedEvent deleted = mail.AssertPublished<OrganizationDeletedEvent>(outbox);
        deleted.TenantId.Should().Be(org.Id.Value);
        deleted.RecipientEmails.Should().Equal(owner.Email!);
    }
}
