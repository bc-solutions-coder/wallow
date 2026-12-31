using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Branding.Application;
using Wallow.Shared.Contracts.Identity;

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
        OrganizationClientInfo? client = await OwnedApplicationAsync(orgId, clientId, ct);
        if (client is null)
        {
            return NotFound();
        }

        return await deleteLogo.ExecuteAsync(Actor(client), ct) switch
        {
            BrandingWriteResult.Saved => NoContent(),
            BrandingWriteResult.Missing => NotFound(),
            BrandingWriteResult.StorageUnavailable => StorageUnavailable(),
            _ => throw new InvalidOperationException("Unknown logo deletion result.")
        };
    }
}
