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
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Identity.Infrastructure.Services;

public sealed class InvitationService(
    IInvitationRepository invitationRepository,
    IMembershipRepository membershipRepository,
    IMessageBus messageBus,
    TimeProvider timeProvider,
    ITenantContext tenantContext,
    IDefaultMemberRoleResolver defaultRoleResolver,
    IdentityDbContext dbContext,
    IDbContextFactory<IdentityDbContext> factory,
    IDbContextOutbox outbox) : IInvitationService
{

    /// <summary>
    /// Creates or renews an invitation in the caller's tenant, preserving an outstanding
    /// token so revocation still addresses the same row.
    /// </summary>
    public async Task<Invitation> CreateInvitationAsync(string email, Guid createdByUserId, CancellationToken ct = default)
    {
        Guid organizationId = tenantContext.TenantId.Value;
        DateTimeOffset expiresAt = timeProvider.GetUtcNow().AddDays(7);

        if (!await AdmissionPolicy.CanDelegateAsync(dbContext, createdByUserId,
            tenantContext.TenantId, null, "member", ct))
        {
            throw AdmissionPolicy.Denied();
        }

        await GuardNotAlreadyAMemberAsync(organizationId, email, ct);

        Invitation? outstanding = await invitationRepository.GetPendingByEmailAsync(organizationId, email, ct);
        Invitation invitation = outstanding ?? NewInvitation(email, expiresAt, createdByUserId);

        if (outstanding is not null)
        {
            if (outstanding.ProductId is not null || outstanding.Role != "member" || outstanding.CreatedBy != createdByUserId)
            {
                throw AdmissionPolicy.Denied();
            }

            outstanding.Renew(expiresAt, createdByUserId, timeProvider);
        }
        else
        {
            invitationRepository.Add(invitation);
        }

        await invitationRepository.SaveChangesAsync(ct);

        // Publish on renewal too so the same token can be emailed again.
        await messageBus.PublishAsync(new InvitationCreatedEvent
        {
            InvitationId = invitation.Id.Value,
            TenantId = invitation.TenantId.Value,
            Email = invitation.Email,
            Token = invitation.Token,
            ExpiresAt = invitation.ExpiresAt
        });

        return invitation;
    }

    /// <summary>
    /// Creates the invitation with the caller's resolved tenant ID.
    /// </summary>
    private Invitation NewInvitation(string email, DateTimeOffset expiresAt, Guid createdByUserId)
    {
        return Invitation.Create(
            tenantContext.TenantId,
            email,
            expiresAt,
            createdByUserId,
            timeProvider);
    }

    /// <summary>
    /// Rejects invitations to an existing active member of the organization.
    /// </summary>
    private async Task GuardNotAlreadyAMemberAsync(Guid organizationId, string email, CancellationToken ct)
    {
        string normalizedEmail = email.ToUpperInvariant();

        WallowUser? user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);

        if (user is null)
        {
            return;
        }

        Membership? membership = await membershipRepository.GetAsync(user.Id, organizationId, ct);

        if (membership?.Status == MembershipStatus.Active)
        {
            throw new BusinessRuleException(IdentityErrors.AlreadyAMember);
        }
    }

    public async Task RevokeInvitationAsync(Guid invitationId, Guid actorId, CancellationToken ct = default)
    {
        InvitationId id = InvitationId.Create(invitationId);
        Invitation invitation = await invitationRepository.GetByIdAsync(id, ct)
            ?? throw new EntityNotFoundException(IdentityErrors.InvitationNotFound, invitationId);

        if (!await AdmissionPolicy.CanDelegateAsync(dbContext, actorId, invitation.TenantId,
            invitation.ProductId, invitation.Role, ct))
        {
            throw AdmissionPolicy.Denied();
        }

        invitation.Revoke(actorId, timeProvider);
        await invitationRepository.SaveChangesAsync(ct);
    }

    public Task<Invitation?> GetInvitationByTokenAsync(string token, CancellationToken ct = default)
    {
        return invitationRepository.GetByTokenAsync(token, ct);
    }

    /// <summary>
    /// Accepts an invitation for its verified recipient without consulting enrollment policy.
    /// </summary>
    public async Task AcceptInvitationAsync(string token, Guid userId, CancellationToken ct = default)
    {
        Invitation invitation = await invitationRepository.GetByTokenAsync(token, ct)
            ?? throw new EntityNotFoundException(IdentityErrors.InvitationNotFound, token);

        await GuardInvitedIdentityAsync(invitation, userId, ct);

        if (invitation.CreatedBy is not Guid issuer || issuer == userId || !await AdmissionPolicy.CanDelegateAsync(
            dbContext, issuer, invitation.TenantId, invitation.ProductId, invitation.Role, ct))
        {
            throw AdmissionPolicy.Denied();
        }

        // Acceptance starts from an account session. Resolve the tenant from the verified token and
        // persist only on a fresh lease, leaving the request's tenant context unchanged.
        await using IdentityDbContext? lease = dbContext.CurrentTenantId == invitation.TenantId
            ? null : await factory.CreateDbContextAsync(ct);
        IdentityDbContext writer = lease ?? dbContext;
        if (lease is not null)
        {
            lease.SetTenant(invitation.TenantId);
            invitation = await lease.Invitations.AsTracking().SingleOrDefaultAsync(i => i.Token == token
                && i.TenantId == invitation.TenantId && i.Id == invitation.Id && i.CreatedBy == issuer
                && i.ProductId == invitation.ProductId && i.Role == invitation.Role && i.Email == invitation.Email, ct)
                ?? throw AdmissionPolicy.Denied();
        }

        if (lease is null && writer.Entry(invitation).State == EntityState.Detached)
        {
            writer.Invitations.Attach(invitation);
        }

        IMembershipRepository members = lease is null ? membershipRepository : new Repositories.MembershipRepository(writer);
        TenantId tenant = invitation.TenantId;
        Membership? membership = await members.GetAsync(userId, tenant.Value, ct);
        bool joined = membership is null or { Status: MembershipStatus.Pending };
        if (membership is { Status: MembershipStatus.Suspended or MembershipStatus.Denied })
        {
            throw new BusinessRuleException(IdentityErrors.MembershipNotReinstatable);
        }

        if (invitation.ProductId is not null && joined && !await AdmissionPolicy.IsTenantAdminAsync(writer, issuer, tenant, ct))
        {
            throw AdmissionPolicy.Denied();
        }

        try
        {
            invitation.Accept(userId, timeProvider);
        }
        catch (BusinessRuleException)
        {
            // An expired invitation has a terminal state, even when no membership was added.
            await writer.SaveChangesAsync(ct);
            throw;
        }

        if (invitation.ProductId is ProductId product)
        {
            Product target = await writer.Products.SingleAsync(p => p.TenantId == tenant && p.Id == product && p.IsActive, ct);
            Membership recipient = await AdmissionPolicy.ActiveMemberAsync(writer, tenant, userId, true, timeProvider, ct);
            await AdmissionPolicy.AddRoleAsync(writer, target, recipient, invitation.Role, issuer, timeProvider, ct);
        }
        else
        {
            Guid role = invitation.Role == "admin"
                ? await AdmissionPolicy.AdminRoleAsync(writer, ct) : await defaultRoleResolver.ResolveAsync(tenant.Value, ct);
            if (membership is null)
            {
                members.Add(Membership.Enroll(userId, tenant, role, timeProvider));
            }
            else if (membership.Status == MembershipStatus.Pending)
            {
                membership.Approve(role, issuer, timeProvider);
            }
            else if (invitation.Role == "admin")
            {
                membership.AssignRole(role, issuer, timeProvider);
            }
        }

        await AdmissionPolicy.SaveRolesAsync(writer, outbox, ct);
        if (joined)
        {
            await messageBus.PublishAsync(new OrganizationMemberAddedEvent
            {
                OrganizationId = tenant.Value,
                TenantId = tenant.Value,
                UserId = userId,
                Email = invitation.Email
            });
        }
    }

    /// <summary>
    /// Requires a verified user whose normalized email matches the invitation,
    /// so possession of a forwarded token alone does not grant membership.
    /// </summary>
    private async Task GuardInvitedIdentityAsync(Invitation invitation, Guid userId, CancellationToken ct)
    {
        WallowUser user = await dbContext.Users
            .FirstOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new EntityNotFoundException(IdentityErrors.UserNotFound, userId);

        if (!user.EmailConfirmed || !user.IsActive)
        {
            throw new BusinessRuleException(IdentityErrors.InvitationEmailNotVerified);
        }

        // Normalize the invitation address to match Identity's stored NormalizedEmail.
        if (!string.Equals(user.NormalizedEmail, invitation.Email.ToUpperInvariant(), StringComparison.Ordinal))
        {
            throw new BusinessRuleException(IdentityErrors.InvitationEmailMismatch);
        }
    }

    public async Task CleanupExpiredAsync(CancellationToken ct = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();

        List<TenantId> owners = await dbContext.Invitations.IgnoreQueryFilters()
            .Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt <= now)
            .Select(i => i.TenantId).Distinct().ToListAsync(ct);
        foreach (TenantId tenant in owners)
        {
            await using IdentityDbContext context = await factory.CreateDbContextAsync(ct);
            context.SetTenant(tenant);
            List<Invitation> expired = await context.Invitations.AsTracking()
                .Where(i => i.TenantId == tenant && i.Status == InvitationStatus.Pending && i.ExpiresAt <= now)
                .ToListAsync(ct);
            foreach (Invitation invitation in expired)
            {
                invitation.MarkExpired();
            }

            await context.SaveChangesAsync(ct);
        }
    }
}
