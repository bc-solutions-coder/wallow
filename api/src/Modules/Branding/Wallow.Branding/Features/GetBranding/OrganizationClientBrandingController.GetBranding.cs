using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Branding.Application.DTOs;

namespace Wallow.Branding.Api.Controllers;

public partial class OrganizationClientBrandingController
{
    /// <summary>
    /// Get an application client's branding.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage and access to the owning organization through the current tenant,
    /// global administration, or client-management membership. Returns the display name, tagline, theme JSON,
    /// and a temporary logo URL when a logo exists. Returns 404 for inaccessible organizations, unknown clients,
    /// service accounts, or missing branding.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(ClientBrandingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClientBrandingDto>> GetBranding(
        Guid orgId, string clientId, CancellationToken ct)
    {
        if (await OwnedApplicationAsync(orgId, clientId, ct) is null)
        {
            return NotFound();
        }

        ClientBrandingDto? branding = await brandingService.GetBrandingAsync(clientId, ct);
        if (branding is null)
        {
            return NotFound();
        }

        return Ok(branding);
    }
}
