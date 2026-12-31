using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public interface IIdentityMailDelivery
{
    Task ReceiveAsync(IntegrationEvent message, CancellationToken cancellationToken);
}

/// <summary>Only an authenticated Identity receipt can supply ownership, recipients and expiry.</summary>
internal static class IdentityMail
{
    internal const string Sender = "identity";

    // A misconfigured non-Identity sender must never let callers supply their own
    // recipient or body for a purpose owned by Identity.
    internal static bool Owns(string purpose) => purpose is
        "MagicLinkRequested" or "OtpCodeRequested" or "EmailVerificationRequested" or "PasswordResetRequested" or
        "EmailVerified" or "PasswordChanged" or "InvitationCreated" or "OrganizationCreated" or
        "OrganizationMemberAdded" or "OrganizationMemberRemoved" or "UserRoleChanged" or "AccessRequested" or
        "OrganizationSuspendedByPlatform" or "ClientSuspendedByPlatform" or "OrganizationDeleted";

    internal static EmailPolicy Policy(IdentityMailReceipt receipt) =>
        receipt.Event is OrganizationCreatedEvent or OrganizationMemberAddedEvent
            ? EmailPolicy.Preference
            : EmailPolicy.Required;

    internal static ManagedEmail Create(IdentityMailReceipt receipt)
    {
        EmailPolicy policy = Policy(receipt);
        UserId? user = policy == EmailPolicy.Preference && receipt.UserId is { } id ? UserId.Create(id) : null;
        return new ManagedEmail(TenantId.Create(receipt.TenantId!.Value), receipt.OperationId, ((IntegrationEvent)receipt.Event).OccurredAt,
            receipt.Purpose, Sender, policy, policy == EmailPolicy.Preference ? receipt.Purpose : null,
            receipt.Recipients.Select(address => new EmailDestination(address, user)).ToArray(),
            receipt.Purpose, "Identity operation", receipt.ExpiresAt, IdentityOperationId: receipt.OperationId);
    }

    internal static bool Matches(IdentityMailReceipt receipt, Guid id, string purpose, DateTimeOffset now)
    {
        if (receipt.Event is not IntegrationEvent source || id == Guid.Empty || id != source.EventId ||
            id != receipt.OperationId || receipt.Purpose != purpose || source.GetType().Name != purpose + "Event" ||
            receipt.ExpiresAt.Kind != DateTimeKind.Utc || receipt.ExpiresAt <= now.UtcDateTime ||
            source.OccurredAt > now.UtcDateTime.AddMinutes(5) || source.OccurredAt < now.UtcDateTime.AddDays(-30))
        {
            return false;
        }

        if (receipt.TenantId is null)
        {
            return receipt.Recipients.Count == 1 && receipt.Event is
                MagicLinkRequestedEvent { TenantId: null } or OtpCodeRequestedEvent { TenantId: null } or
                EmailVerificationRequestedEvent { TenantId: null } or PasswordResetRequestedEvent { TenantId: null } or
                EmailVerifiedEvent { TenantId: null } or PasswordChangedEvent { TenantId: null };
        }

        Guid owner = receipt.Event switch
        {
            InvitationCreatedEvent m => m.TenantId,
            OrganizationCreatedEvent m => m.TenantId,
            OrganizationMemberAddedEvent m => m.TenantId,
            OrganizationMemberRemovedEvent m => m.TenantId,
            UserRoleChangedEvent m => m.TenantId,
            AccessRequestedEvent m => m.TenantId,
            OrganizationSuspendedByPlatformEvent m => m.TenantId,
            ClientSuspendedByPlatformEvent m => m.OrganizationId,
            OrganizationDeletedEvent m => m.TenantId,
            _ => Guid.Empty
        };
        return owner != Guid.Empty && owner == receipt.TenantId;
    }
}
