using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Application.Interfaces;

/// <summary>The account that owned the credential at issuance and redemption.</summary>
public sealed record IdentityMailClaim(Guid OperationId, Guid UserId, string Email, string? SecurityStamp)
{
    public override string ToString() => OperationId.ToString();
}

/// <summary>Only Identity may issue or consume these operations.</summary>
public interface IIdentityMailIssuer : IIdentityMailReader
{
    Task RecordAsync(IntegrationEvent message, WallowUser? user = null, string? credential = null);
    Task<IdentityMailClaim?> TryClaimAsync(Guid userId, string purpose, string credential);
    Task ReleaseClaimAsync(Guid userId, string purpose, Guid operationId);
}

public static class IdentityMailEvents
{
    // The store owns the only transport copy of credentials. Neither the Wolverine inbox
    // nor a dead letter should ever contain a login code, bearer link or callback URL.
    public static async Task<T> PrepareAsync<T>(this IIdentityMailIssuer issuer, T message,
        WallowUser? user = null, string? credential = null) where T : IntegrationEvent
    {
        await issuer.RecordAsync(message, user, credential);
        IntegrationEvent notification = message switch
        {
            MagicLinkRequestedEvent m => m with { Token = "", ReturnUrl = null },
            OtpCodeRequestedEvent m => m with { Code = "" },
            EmailVerificationRequestedEvent m => m with { VerifyUrl = "" },
            PasswordResetRequestedEvent m => m with { ResetToken = "", ResetUrl = "" },
            InvitationCreatedEvent m => m with { Token = "" },
            _ => message
        };
        return (T)notification;
    }
}
