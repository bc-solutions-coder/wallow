using System.Buffers.Text;
using System.Security.Cryptography;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Domain.Identity;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Domain.Entities;

public sealed class Invitation : AggregateRoot<InvitationId>, ITenantScoped
{
    public TenantId TenantId { get; init; }
    public ProductId? ProductId { get; private set; }
    public string Role { get; private set; } = "member";

    public static Invitation Issue(TenantId tenantId, ProductId? productId, string email, string role,
        DateTimeOffset expiresAt, Guid issuer, TimeProvider time)
    {
        Invitation invitation = Create(tenantId, email, expiresAt, issuer, time);
        invitation.ProductId = productId;
        invitation.Role = role;
        return invitation;
    }

    public string Email { get; private set; } = string.Empty;
    public string Token { get; private set; } = string.Empty;
    public InvitationStatus Status { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid? AcceptedByUserId { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private Invitation() { } // EF Core

    private Invitation(
        TenantId tenantId,
        string email,
        DateTimeOffset expiresAt,
        Guid createdByUserId,
        TimeProvider timeProvider)
    {
        Id = InvitationId.New();
        TenantId = tenantId;
        Email = email;
        Token = GenerateToken();
        Status = InvitationStatus.Pending;
        ExpiresAt = expiresAt;
        SetCreated(timeProvider.GetUtcNow(), createdByUserId);
    }

    public static Invitation Create(
        TenantId tenantId,
        string email,
        DateTimeOffset expiresAt,
        Guid createdByUserId,
        TimeProvider timeProvider)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new BusinessRuleException(IdentityErrors.InvitationEmailRequired);
        }

        return new Invitation(
            TenantScope.Require(tenantId),
            email,
            expiresAt,
            createdByUserId,
            timeProvider);
    }

    /// <summary>
    /// Accepts a pending, unexpired invitation. Checks expiry here because a pending row
    /// may have expired since the last sweep; rejection marks such a row Expired.
    /// </summary>
    public void Accept(Guid userId, TimeProvider timeProvider)
    {
        if (Status != InvitationStatus.Pending)
        {
            throw new BusinessRuleException(IdentityErrors.InvitationNotPending, $"Cannot accept invitation with status '{Status}'");
        }

        if (timeProvider.GetUtcNow() >= ExpiresAt)
        {
            Status = InvitationStatus.Expired;

            throw new BusinessRuleException(IdentityErrors.InvitationExpired);
        }

        Status = InvitationStatus.Accepted;
        AcceptedByUserId = userId;
        SetUpdated(timeProvider.GetUtcNow(), userId);
    }

    /// <summary>
    /// Changes the pending invitation's expiry without replacing its token.
    /// Re-inviting reuses this row so revocation still addresses the same invitation.
    /// </summary>
    public void Renew(DateTimeOffset expiresAt, Guid actorId, TimeProvider timeProvider)
    {
        if (Status != InvitationStatus.Pending)
        {
            throw new BusinessRuleException(IdentityErrors.InvitationNotPending, $"Cannot renew invitation with status '{Status}'");
        }

        ExpiresAt = expiresAt;
        SetUpdated(timeProvider.GetUtcNow(), actorId);
    }

    public void Revoke(Guid actorId, TimeProvider timeProvider)
    {
        if (Status != InvitationStatus.Pending)
        {
            throw new BusinessRuleException(IdentityErrors.InvitationNotPending, $"Cannot revoke invitation with status '{Status}'");
        }

        Status = InvitationStatus.Revoked;
        SetUpdated(timeProvider.GetUtcNow(), actorId);
    }

    public void MarkExpired()
    {
        if (Status != InvitationStatus.Pending)
        {
            throw new BusinessRuleException(IdentityErrors.InvitationNotPending, $"Cannot expire invitation with status '{Status}'");
        }

        Status = InvitationStatus.Expired;
    }

    // Generates a 32-byte base64url-encoded token
    private static string GenerateToken() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}
