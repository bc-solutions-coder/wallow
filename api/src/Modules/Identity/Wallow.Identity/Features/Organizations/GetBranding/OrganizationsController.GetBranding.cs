using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Get organization branding.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsRead. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns stored logo and colors,
    /// or 404 when no branding exists in the resolved tenant. displayName is not stored by this endpoint and is
    /// returned as null.
    /// </remarks>
    [HttpGet("{id:guid}/branding")]
    [HasPermission(PermissionType.OrganizationsRead)]
    public async Task<ActionResult<OrganizationBrandingResponse>> GetBranding(Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsRead, ct))
        {
            return NotFound();
        }

        OrganizationBrandingDto? branding = await orgService.GetBrandingAsync(id, ct);
        if (branding is null)
        {
            return NotFound();
        }

        return Ok(new OrganizationBrandingResponse(
            branding.DisplayName,
            branding.LogoUrl,
            branding.PrimaryColor,
            branding.AccentColor));
    }
}
