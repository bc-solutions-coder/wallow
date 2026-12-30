using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Get a proposed organization logo URL.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsUpdate. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Accepts a multipart file and
    /// returns a URL based on its filename. This endpoint currently does not store the file or update the
    /// organization branding.
    /// </remarks>
    [HttpPost("{id:guid}/branding/logo")]
    [HasPermission(PermissionType.OrganizationsUpdate)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(OrganizationLogoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<object>> UploadBrandingLogo(
        Guid id, IFormFile file, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsUpdate, ct))
        {
            return NotFound();
        }

        Guid actorId = Guid.Parse(User.GetUserId()!);
        await using Stream stream = file.OpenReadStream();
        string logoUrl = await orgService.UploadBrandingLogoAsync(
            id, stream, file.FileName, file.ContentType, actorId, ct);

        return Ok(new { LogoUrl = logoUrl });
    }
}
