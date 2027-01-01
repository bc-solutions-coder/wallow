using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.SeederService;

/// <summary>
/// Seeded organizations and memberships publish to NullMessageBus. Do not create
/// delivery receipts for those discarded events or permit credential issuance.
/// </summary>
internal sealed class SeedMailIssuer : IIdentityMailIssuer
{
    public Task RecordAsync(IntegrationEvent message, WallowUser? user = null, string? credential = null)
    {
        if (message is not (OrganizationCreatedEvent or OrganizationMemberAddedEvent) ||
            user is not null || credential is not null)
        {
            throw new NotSupportedException("The seeder cannot issue Identity mail.");
        }

        return Task.CompletedTask;
    }

    public Task<IdentityMailReceipt?> FindAsync(Guid operationId, CancellationToken cancellationToken)
        => Task.FromResult<IdentityMailReceipt?>(null);

    public Task<IdentityMailClaim?> TryClaimAsync(Guid userId, string purpose, string credential)
        => throw new NotSupportedException("The seeder cannot claim Identity credentials.");

    public Task ReleaseClaimAsync(Guid userId, string purpose, Guid operationId)
        => throw new NotSupportedException("The seeder cannot release Identity credentials.");
}
