using Microsoft.Extensions.Logging;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Infrastructure.Handlers;

/// <summary>
/// Revokes API keys for the deleted organization. Redelivery skips revoked rows.
/// </summary>
public sealed partial class OrganizationDeletedHandler(
    IApiKeyRepository apiKeys,
    ILogger<OrganizationDeletedHandler> logger)
{
    public async Task HandleAsync(OrganizationDeletedEvent message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The event's organization can differ from the publisher's ambient tenant.
        apiKeys.UseTenant(message.OrganizationId);
        List<ApiKey> keys = await apiKeys.ListByTenantAsync(message.OrganizationId, ct);

        int revoked = 0;
        foreach (ApiKey key in keys)
        {
            if (!key.IsRevoked)
            {
                await apiKeys.RevokeAsync(key.Id, message.OrganizationId, message.ActorId, ct);
                revoked++;
            }
        }

        LogTenantKeysRevoked(revoked, keys.Count, message.OrganizationId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Revoked {RevokedCount} of {TotalCount} API keys for deleted organization {OrganizationId}")]
    private partial void LogTenantKeysRevoked(int revokedCount, int totalCount, Guid organizationId);
}
