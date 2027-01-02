using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using static Wallow.Identity.Infrastructure.Services.AdmissionPolicy;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Administrative requests remain tenant-free. Invitation writes lease their own verified scope.</summary>
public sealed class AdmissionDirectory(
    IdentityDbContext db, IDbContextFactory<IdentityDbContext> factory, TimeProvider time, IMessageBus bus,
    IDbContextOutbox outbox) : IAdmissionDirectory
{
    public async Task<IReadOnlyList<RosterMember>> MembersAsync(Guid actor, Guid tenantId, Guid? productId,
        string? query, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId? product = productId is Guid id ? ProductId.Create(id) : null;
        bool tenantAdmin = await IsTenantAdminAsync(db, actor, tenant, ct);
        if (product is null ? !tenantAdmin : !await IsProductAdminAsync(db, actor, tenant, product.Value, ct))
        {
            throw Denied();
        }

        Guid admin = await AdminRoleAsync(db, ct);
        string filter = query?.Trim().ToUpperInvariant() ?? string.Empty;
        IQueryable<Person> roster = from m in db.Memberships
                                    join user in db.Users on m.UserId equals user.Id
                                    where m.TenantId == tenant && m.Status == MembershipStatus.Active && user.IsActive
                                        && user.Email != null && user.NormalizedEmail != null
                                        && (filter == "" || user.NormalizedEmail.Contains(filter))
                                    orderby user.NormalizedEmail
                                    select new Person(user.Id, user.Email!, m.Roles.Any(r => r.RoleId == admin));
        List<Person> rows = await roster.Take(100).ToListAsync(ct);
        Guid[] users = rows.Select(r => r.Id).ToArray();
        List<ProductAdmission> grants = product is null ? [] : await db.ProductAdmissions
            .Where(a => a.TenantId == tenant && a.ProductId == product.Value && users.Contains(a.UserId)).ToListAsync(ct);
        return rows.Select(r => new RosterMember(r.Id, r.Email, tenantAdmin && r.Admin ? "admin" : "member",
            grants.Where(a => a.UserId == r.Id).Select(a => a.Role).Order().ToList())).ToList();
    }

    public Task UpdateMemberAsync(Guid actor, Guid tenantId, Guid userId, MemberRole request, CancellationToken ct) =>
        EditMemberAsync(actor, tenantId, userId, request.Role, ct);

    public Task RemoveMemberAsync(Guid actor, Guid tenantId, Guid userId, CancellationToken ct) =>
        EditMemberAsync(actor, tenantId, userId, null, ct);

    private async Task EditMemberAsync(Guid actor, Guid tenantId, Guid userId, string? role, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        bool platform = await CanDelegateAsync(db, actor, tenant, null, "admin", ct);
        if (actor == userId || role is not (null or "admin" or "member")
            || (!platform && !await IsTenantAdminAsync(db, actor, tenant, ct)))
        {
            throw Denied();
        }

        Membership member = await ActiveMemberAsync(db, tenant, userId, false, time, ct);
        Guid admin = await AdminRoleAsync(db, ct);
        if (!platform && (member.RoleIds.Contains(admin) || role == "admin"))
        {
            throw Denied();
        }

        if (role is null)
        {
            db.Memberships.Remove(member);
        }
        else
        {
            foreach (Guid old in member.RoleIds.Where(id => role != "admin" || id != admin))
            {
                member.RemoveRole(old, actor, time);
            }

            if (role == "admin")
            {
                member.AssignRole(admin, actor, time);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    public Task GrantAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, string role, CancellationToken ct) =>
        EditGrantAsync(actor, tenantId, productId, userId, role, true, ct);

    public Task RevokeAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, string role, CancellationToken ct) =>
        EditGrantAsync(actor, tenantId, productId, userId, role, false, ct);

    private async Task EditGrantAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, string role, bool grant, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId product = ProductId.Create(productId);
        if (actor == userId || !await CanDelegateAsync(db, actor, tenant, product, role, ct))
        {
            throw Denied();
        }

        if (grant)
        {
            Membership member = await ActiveMemberAsync(db, tenant, userId, false, time, ct);
            Product target = await RequireProductAsync(tenant, product, ct);
            if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.EmailConfirmed, ct))
            {
                throw Denied();
            }

            await AddRoleAsync(db, target, member, role, actor, time, ct);
        }
        else
        {
            ProductAdmission? admission = await db.ProductAdmissions.SingleOrDefaultAsync(a =>
                a.TenantId == tenant && a.ProductId == product && a.UserId == userId && a.Role == role, ct);
            if (admission is not null)
            {
                db.ProductAdmissions.Remove(admission);
            }
        }

        await SaveRolesAsync(db, outbox, ct);
    }

    public async Task<IReadOnlyList<ManagedInvitation>> InvitationsAsync(Guid actor, Guid tenantId, Guid? productId, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId? product = productId is Guid id ? ProductId.Create(id) : null;
        bool administrator = await IsTenantAdminAsync(db, actor, tenant, ct);
        bool platform = await CanDelegateAsync(db, actor, tenant, null, "admin", ct);
        if (product is null ? !administrator && !platform : !await IsProductAdminAsync(db, actor, tenant, product.Value, ct))
        {
            throw Denied();
        }

        await using IdentityDbContext context = await factory.CreateDbContextAsync(ct);
        context.SetTenant(tenant);
        List<Invitation> results = await context.Invitations.Where(i => i.TenantId == tenant && i.ProductId == product
            && (administrator || (platform && i.Role == "admin") || (product != null && i.Role == "customer")))
            .OrderByDescending(i => i.CreatedAt).Take(100).ToListAsync(ct);
        return results.Select(View).ToList();
    }

    public async Task<ManagedInvitation> InviteAsync(Guid actor, Guid tenantId, InviteRecipient request, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId? product = request.ProductId is Guid id ? ProductId.Create(id) : null;
        if (!await CanDelegateAsync(db, actor, tenant, product, request.Role, ct))
        {
            throw Denied();
        }

        string email = request.Email.Trim().ToUpperInvariant();
        if (email.Length > 256 || await db.Users.AnyAsync(u => u.Id == actor && u.NormalizedEmail == email, ct)
            || (product is not null && !await IsTenantAdminAsync(db, actor, tenant, ct)
                && !await db.Memberships.AnyAsync(m => m.TenantId == tenant && m.Status == MembershipStatus.Active
                    && db.Users.Any(u => u.Id == m.UserId && u.NormalizedEmail == email), ct)))
        {
            throw Denied();
        }

        await using IdentityDbContext context = await factory.CreateDbContextAsync(ct);
        context.SetTenant(tenant);
        Invitation? old = await context.Invitations.AsTracking().SingleOrDefaultAsync(i =>
            i.TenantId == tenant && i.Email == email && i.ProductId == product && i.Status == InvitationStatus.Pending, ct);
        DateTimeOffset deadline = time.GetUtcNow().AddDays(7);
        Invitation invitation = old ?? Invitation.Issue(tenant, product, email, request.Role, deadline, actor, time);
        if (old is null)
        {
            context.Invitations.Add(invitation);
        }
        else if (old.CreatedBy == actor && old.Role == request.Role)
        {
            old.Renew(deadline, actor, time);
        }
        else
        {
            throw Denied();
        }

        await context.SaveChangesAsync(ct);
        await bus.PublishAsync(new InvitationCreatedEvent
        {
            TenantId = tenantId, InvitationId = invitation.Id.Value, Email = invitation.Email,
            Token = invitation.Token, ExpiresAt = invitation.ExpiresAt
        });
        return View(invitation);
    }

    public async Task RevokeInvitationAsync(Guid actor, Guid tenantId, Guid invitationId, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        InvitationId id = InvitationId.Create(invitationId);
        Invitation invitation = await db.Invitations.IgnoreQueryFilters()
            .SingleOrDefaultAsync(i => i.Id == id && i.TenantId == tenant, ct) ?? throw Denied();
        if (!await CanDelegateAsync(db, actor, tenant, invitation.ProductId, invitation.Role, ct))
        {
            throw Denied();
        }

        await using IdentityDbContext context = await factory.CreateDbContextAsync(ct);
        context.SetTenant(tenant);
        context.Invitations.Attach(invitation);
        invitation.Revoke(actor, time);
        await context.SaveChangesAsync(ct);
    }

    public async Task SetEnrollmentAsync(Guid actor, Guid tenantId, Guid productId, EnrollmentMode request, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        if (!await IsTenantAdminAsync(db, actor, tenant, ct))
        {
            throw Denied();
        }

        Product product = await RequireProductAsync(tenant, ProductId.Create(productId), ct);
        product.ChangeEnrollment(request.Mode);
        await db.SaveChangesAsync(ct);
    }

    public async Task<EnrollmentResult> JoinAsync(Guid actor, Guid tenantId, Guid productId, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId id = ProductId.Create(productId);
        Product product = await RequireProductAsync(tenant, id, ct);
        if (product.Enrollment == "invite" || !await db.Users.AnyAsync(u => u.Id == actor && u.IsActive && u.EmailConfirmed, ct))
        {
            throw Denied();
        }

        if (product.Enrollment == "approval")
        {
            if (!await db.ProductJoinRequests.AnyAsync(r => r.TenantId == tenant && r.ProductId == id && r.UserId == actor, ct))
            {
                db.ProductJoinRequests.Add(ProductJoinRequest.Create(product, actor, time));
                await db.SaveChangesAsync(ct);
            }

            return new EnrollmentResult(true);
        }

        Membership member = await ActiveMemberAsync(db, tenant, actor, product.Enrollment == "public", time, ct);
        await AddRoleAsync(db, product, member, "customer", actor, time, ct);
        await SaveRolesAsync(db, outbox, ct);
        return new EnrollmentResult(false);
    }

    public async Task<IReadOnlyList<JoinApplicant>> ApplicantsAsync(Guid actor, Guid tenantId, Guid productId, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId id = ProductId.Create(productId);
        if (!await IsTenantAdminAsync(db, actor, tenant, ct))
        {
            throw Denied();
        }

        await RequireProductAsync(tenant, id, ct);
        return await (from r in db.ProductJoinRequests
                      join u in db.Users on r.UserId equals u.Id
                      where r.TenantId == tenant && r.ProductId == id && u.IsActive && u.EmailConfirmed
                      orderby r.RequestedAt
                      select new JoinApplicant(r.UserId, u.Email!)).Take(100).ToListAsync(ct);
    }

    public async Task ReviewAsync(Guid actor, Guid tenantId, Guid productId, Guid userId, JoinDecision request, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(tenantId);
        ProductId id = ProductId.Create(productId);
        if (actor == userId || !await IsTenantAdminAsync(db, actor, tenant, ct))
        {
            throw Denied();
        }

        ProductJoinRequest pending = await db.ProductJoinRequests.SingleOrDefaultAsync(r =>
            r.TenantId == tenant && r.ProductId == id && r.UserId == userId, ct) ?? throw Denied();
        if (request.Approve)
        {
            Product product = await RequireProductAsync(tenant, id, ct);
            if (product.Enrollment != "approval" || !await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.EmailConfirmed, ct))
            {
                throw Denied();
            }

            Membership member = await ActiveMemberAsync(db, tenant, userId, true, time, ct);
            await AddRoleAsync(db, product, member, "customer", actor, time, ct);
        }

        db.ProductJoinRequests.Remove(pending);
        await SaveRolesAsync(db, outbox, ct);
    }

    private async Task<Product> RequireProductAsync(TenantId tenant, ProductId id, CancellationToken ct) =>
        await db.Products.AsTracking().SingleOrDefaultAsync(p => p.TenantId == tenant && p.Id == id && p.IsActive
            && db.Tenants.Any(t => t.Id == tenant && t.IsActive && t.PlatformSuspendedAt == null), ct)
            ?? throw new EntityNotFoundException(IdentityErrors.DirectoryEntryNotFound, id.Value);

    private ManagedInvitation View(Invitation i) =>
        new(i.Id.Value, i.Email, i.ProductId?.Value, i.Role,
            i.Status == InvitationStatus.Pending && i.ExpiresAt <= time.GetUtcNow() ? "Expired" : i.Status.ToString(), i.ExpiresAt);

    private sealed record Person(Guid Id, string Email, bool Admin);
}
