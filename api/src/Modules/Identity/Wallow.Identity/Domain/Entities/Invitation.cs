using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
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
    public string Email { get; private set; } = string.Empty;
    // Only the instance that issued the invitation needs the bearer. Other readers get no token.
    public string Token { get; private set; } = string.Empty;
    internal string TokenDigest { get; private set; } = string.Empty;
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
        RotateToken();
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
    /// Replaces the token and deadline so previously delivered links stop working.
    /// Re-inviting reuses this row so revocation still addresses the same invitation.
    /// </summary>
    public void Renew(DateTimeOffset expiresAt, Guid actorId, TimeProvider timeProvider)
    {
        if (Status != InvitationStatus.Pending)
        {
            throw new BusinessRuleException(IdentityErrors.InvitationNotPending, $"Cannot renew invitation with status '{Status}'");
        }

        RotateToken();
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

    private void RotateToken()
    {
        Token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        TokenDigest = Digest(Token);
    }

    // The token has 256 bits of random entropy. Match the migration's UTF-8 and hex encoding.
    internal static string Digest(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
