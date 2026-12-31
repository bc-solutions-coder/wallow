using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain.Entities;
using Wallow.Shared.Contracts.Branding.Events;

namespace Wallow.Branding.Application;

public sealed class DeleteLogoWorkflow(
    IClientBrandingRepository repository,
    ClientLogoStorage logos,
    BrandingWrite completion,
    TimeProvider clock)
{
    public async Task<BrandingWriteResult> ExecuteAsync(BrandingActor actor, CancellationToken ct)
    {
        string clientId = actor.Client.ClientId;
        ClientBranding? existing = await repository.GetByClientIdAsync(clientId, ct);
        if (existing is null)
        {
            return BrandingWriteResult.Missing;
        }

        if (string.IsNullOrEmpty(existing.LogoStorageKey))
        {
            return BrandingWriteResult.Saved;
        }

        if (!logos.Available)
        {
            return BrandingWriteResult.StorageUnavailable;
        }

        string previous = existing.LogoStorageKey;
        existing.ClearLogo(clock);
        string? displaced;
        try
        {
            ClientBrandingUpdatedEvent updated = actor.Updated(existing.DisplayName);
            displaced = await repository.SaveChangesAndPublishAsync(updated, ct);
        }
        catch
        {
            await completion.RecoverAsync(clientId, previous, null);
            throw;
        }

        await completion.CommittedAsync(clientId, displaced, null);
        return BrandingWriteResult.Saved;
    }
}
