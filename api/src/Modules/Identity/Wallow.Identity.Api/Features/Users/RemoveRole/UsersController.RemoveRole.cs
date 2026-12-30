using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Api.Controllers;

public partial class UsersController
{
    /// <summary>
    /// Remove a role from an organization member.
    /// </summary>
    /// <remarks>
    /// Requires RolesUpdate and an active membership for the target user in the resolved tenant. Removes the named
    /// role from that membership while retaining other roles. A missing membership returns 404.
    /// </remarks>
    [HttpDelete("{userId:guid}/roles/{roleName}")]
    [HasPermission(PermissionType.RolesUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult> RemoveRole(Guid userId, string roleName, CancellationToken ct,
        [FromQuery] Guid? expectedOrganizationId = null)
    {
        // A switch in another tab changes the session even when this roster remains visible.
        if (expectedOrganizationId.HasValue && expectedOrganizationId.Value != tenantContext.TenantId.Value)
        {
            return this.Problem(IdentityErrors.ActiveOrganizationChanged);
        }

        if (!await UserBelongsToTenantAsync(userId, ct))
        {
            return NotFound();
        }

        await userManagement.RemoveRoleAsync(userId, tenantContext.TenantId.Value, roleName, ActorId(), ct);
        return NoContent();
    }
}
