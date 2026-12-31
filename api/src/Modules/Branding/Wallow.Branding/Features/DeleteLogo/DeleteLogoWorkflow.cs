using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain.Entities;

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
            displaced = await repository.SaveChangesAndPublishAsync(actor.Updated(existing.DisplayName), ct);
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
