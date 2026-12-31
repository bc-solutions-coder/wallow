using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Branding.Application;
using Wallow.Branding.Domain.Entities;

namespace Wallow.Branding.Api.Controllers;

public partial class OrganizationClientBrandingController
{
    /// <summary>
    /// Remove an application client's logo.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage and access to the owning organization through the current tenant,
    /// global administration, or client-management membership. Deletes the stored logo and clears its URL while
    /// preserving the other branding fields. Returns no content if the branding already has no logo, or 404 for
    /// inaccessible clients, service accounts, or missing branding.
    /// </remarks>
    [HttpDelete("logo")]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteLogo(Guid orgId, string clientId, CancellationToken ct)
    {
        if (await OwnedApplicationAsync(orgId, clientId, ct) is null)
        {
            return NotFound();
        }

        ClientBranding? existing = await repository.GetByClientIdAsync(clientId, ct);
        if (existing is null)
        {
            return NotFound();
        }

        if (string.IsNullOrEmpty(existing.LogoStorageKey))
        {
            return NoContent();
        }

        Guid actorId = ActorId();

        string previous = existing.LogoStorageKey;
        existing.ClearLogo(timeProvider);
        string? displaced;
        try
        {
            displaced = await repository.SaveChangesAndPublishAsync(
                UpdatedEvent(clientId, orgId, actorId, existing.DisplayName), ct);
        }
        catch
        {
            await ReconcileLogosAsync(clientId, previous, null);
            throw;
        }

        brandingService.InvalidateCache(clientId);
        await LogoCleanup.DeleteAsync(storageProvider, displaced, logger);
        return NoContent();
    }
}
