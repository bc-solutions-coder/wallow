using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Update organization branding.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsUpdate. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Replaces the logo URL and
    /// primary color, preserving the accent color. displayName is echoed in this response but is not persisted.
    /// </remarks>
    [HttpPut("{id:guid}/branding")]
    [HasPermission(PermissionType.OrganizationsUpdate)]
    public async Task<ActionResult<OrganizationBrandingResponse>> UpdateBranding(
        Guid id, UpdateOrganizationBrandingRequest request, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsUpdate, ct))
        {
            return NotFound();
        }

        Guid actorId = Guid.Parse(User.GetUserId()!);
        OrganizationBrandingDto branding = await orgService.UpdateBrandingAsync(
            id, request.DisplayName, request.LogoUrl, request.PrimaryColor, actorId, ct);

        return Ok(new OrganizationBrandingResponse(
            branding.DisplayName,
            branding.LogoUrl,
            branding.PrimaryColor,
            branding.AccentColor));
    }
}
