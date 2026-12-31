using Microsoft.Extensions.Logging;
using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Contracts.Identity;

namespace Wallow.Branding.Application;

public sealed record BrandingActor(OrganizationClientInfo Client, Guid ActorId, string? IpAddress)
{
    public ClientBrandingUpdatedEvent Updated(string displayName) => new()
    {
        ClientId = Client.ClientId,
        OrganizationId = Client.OrganizationId,
        ActorId = ActorId,
        DisplayName = displayName,
        IpAddress = IpAddress
    };
}

public enum BrandingWriteResult
{
    Saved,
    Missing,
    StorageUnavailable
}

/// <summary>Both logo mutations have the same post-commit and uncertain-commit rules.</summary>
public sealed partial class BrandingWrite(
    IClientBrandingRepository repository,
    IClientBrandingService branding,
    ClientLogoStorage logos,
    ILogger<BrandingWrite> logger)
{
    public Task CommittedAsync(string clientId, string? displaced, string? current)
    {
        branding.InvalidateCache(clientId);
        return logos.DeleteAsync(LogoRemovalPolicy.AfterCommit(displaced, current));
    }

    public async Task RecoverAsync(string clientId, string? previous, string? candidate)
    {
        string? committed = null;
        bool confirmed = false;
        try
        {
            if (previous is null && candidate is null)
            {
                return;
            }

            // Never trust the tracked row after a failed commit or reuse a canceled request token.
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
            committed = await repository.FindCommittedLogoAsync(clientId, timeout.Token);
            confirmed = true;
        }
        catch (Exception ex)
        {
            LogUnknownCommit(ex, clientId, previous, candidate);
        }
        finally
        {
            branding.InvalidateCache(clientId);
        }

        foreach (string key in LogoRemovalPolicy.AfterFailure(previous, candidate, confirmed, committed))
        {
            await logos.DeleteAsync(key);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not verify branding commit for {ClientId}, keeping {Previous} and {Staged}")]
    private partial void LogUnknownCommit(Exception exception, string clientId, string? previous, string? staged);
}
