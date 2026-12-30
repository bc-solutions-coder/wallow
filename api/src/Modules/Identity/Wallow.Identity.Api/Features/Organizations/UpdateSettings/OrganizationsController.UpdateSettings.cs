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
    /// Replace organization MFA settings.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsUpdate. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Omitted requireMfa and
    /// mfaGracePeriodDays become false and zero; passwordless login is disabled. A positive grace period with
    /// required MFA sets a new deadline for active members without MFA; allowedLoginMethods and defaultMemberRole are
    /// currently ignored.
    /// </remarks>
    [HttpPut("{id:guid}/settings")]
    [HasPermission(PermissionType.OrganizationsUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UpdateSettings(Guid id, UpdateOrganizationSettingsRequest request, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsUpdate, ct))
        {
            return NotFound();
        }

        Guid actorId = Guid.Parse(User.GetUserId()!);
        await orgService.UpdateSettingsAsync(id, request.RequireMfa ?? false, false, request.MfaGracePeriodDays ?? 0, actorId, ct);
        return NoContent();
    }
}
