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
    /// Permanently delete an organization.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsDelete. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. confirmName must exactly match
    /// the organization name. Revokes access and deletes the organization, memberships, clients, invitations, and
    /// identity settings, then requests cleanup in other modules.
    /// </remarks>
    [HttpDelete("{id:guid}")]
    [HasPermission(PermissionType.OrganizationsDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(Guid id, DeleteOrganizationRequest request, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsDelete, ct))
        {
            return NotFound();
        }

        await orgService.DeleteAsync(id, request.ConfirmName, ActorId(), User.IsGlobalAdmin(), ct);
        return NoContent();
    }
}
