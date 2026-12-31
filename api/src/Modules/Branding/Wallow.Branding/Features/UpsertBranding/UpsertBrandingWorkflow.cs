using Wallow.Branding.Application.Exceptions;
using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Domain.Entities;
using Wallow.Shared.Contracts.Branding.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Branding.Application;

public sealed class UpsertBrandingWorkflow(
    IClientBrandingRepository repository,
    ClientLogoStorage logos,
    BrandingWrite completion,
    TimeProvider clock)
{
    public async Task<BrandingWriteResult> ExecuteAsync(
        BrandingActor actor, string displayName, string? tagline, string? themeJson,
        Stream? logo, string? contentType, CancellationToken ct)
    {
        if (logo is not null && !logos.Available)
        {
            return BrandingWriteResult.StorageUnavailable;
        }

        string clientId = actor.Client.ClientId;
        ClientBranding? existing = await repository.GetByClientIdAsync(clientId, ct);
        string? candidate = logo is null ? null : await logos.StageAsync(clientId, logo, contentType!, ct);
        string? previous = candidate is null ? null : existing?.LogoStorageKey;
        string? displaced;
        try
        {
            if (existing is not null)
            {
                ApplyRequest(existing);
            }
            else
            {
                repository.UseTenant(TenantId.Create(actor.Client.OrganizationId));
                repository.Add(ClientBranding.Create(clientId, displayName, tagline, candidate, themeJson, clock));
            }

            ClientBrandingUpdatedEvent updated = actor.Updated(displayName);
            try
            {
                displaced = await repository.SaveChangesAndPublishAsync(updated, ct);
            }
            catch (DuplicateClientBrandingException)
            {
                // Registration won the insert. Its detached loser may retry once as an update.
                existing = await repository.GetByClientIdAsync(clientId, ct);
                if (existing is null)
                {
                    await logos.DeleteAsync(candidate);
                    return BrandingWriteResult.Missing;
                }

                previous = candidate is null ? null : existing.LogoStorageKey;
                ApplyRequest(existing);
                displaced = await repository.SaveChangesAndPublishAsync(updated, ct);
            }
        }
        catch (ClientBrandingConcurrentlyDeletedException)
        {
            await logos.DeleteAsync(candidate);
            return BrandingWriteResult.Missing;
        }
        catch
        {
            await completion.RecoverAsync(clientId, previous, candidate);
            throw;
        }

        await completion.CommittedAsync(clientId, displaced, candidate);
        return BrandingWriteResult.Saved;

        void ApplyRequest(ClientBranding target) =>
            target.Update(displayName, tagline, candidate ?? target.LogoStorageKey, themeJson, clock);
    }
}
