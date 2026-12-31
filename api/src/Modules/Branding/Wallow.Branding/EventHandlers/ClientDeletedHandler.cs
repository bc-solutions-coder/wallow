using Microsoft.Extensions.Logging;
using Wallow.Branding.Application;
using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Branding.Infrastructure.Handlers;

/// <summary>
/// Deletes the client's branding row, logo object and cached copy after Identity reports deletion.
/// </summary>
public sealed partial class ClientDeletedHandler(
    IClientBrandingRepository brandings,
    IClientBrandingService brandingService,
    ClientLogoStorage logos,
    ILogger<ClientDeletedHandler> logger)
{
    public async Task HandleAsync(ClientDeletedEvent message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);

        ClientBranding? branding = await brandings.GetByClientIdAsync(message.ClientId, ct);
        if (branding is null)
        {
            return;
        }

        brandings.Remove(branding);
        await brandings.SaveChangesAsync(ct);
        brandingService.InvalidateCache(message.ClientId);
        await logos.DeleteAsync(branding.LogoStorageKey);

        LogBrandingDeleted(message.ClientId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted the branding of deleted client {ClientId}")]
    private partial void LogBrandingDeleted(string clientId);
}
