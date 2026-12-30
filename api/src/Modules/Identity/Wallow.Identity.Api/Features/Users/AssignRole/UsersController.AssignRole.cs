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
    /// Assign a role to an organization member.
    /// </summary>
    /// <remarks>
    /// Requires RolesUpdate and an active membership for the target user in the resolved tenant. Adds an existing
    /// named role to that membership without replacing other roles. Reserved global-administrator role names are
    /// rejected.
    /// </remarks>
    [HttpPost("{userId:guid}/roles")]
    [HasPermission(PermissionType.RolesUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult> AssignRole(
        Guid userId,
        [FromBody] AssignRoleRequest request,
        CancellationToken ct,
        [FromQuery] Guid? expectedOrganizationId = null)
    {
        // A switch in another tab changes the session even when this roster remains visible.
        if (expectedOrganizationId.HasValue && expectedOrganizationId.Value != tenantContext.TenantId.Value)
        {
            return this.Problem(IdentityErrors.ActiveOrganizationChanged);
        }

        if (IsReservedRoleName(request.RoleName))
        {
            return (ActionResult)Result.Failure(IdentityErrors.ReservedRoleName).ToActionResult();
        }

        if (!await UserBelongsToTenantAsync(userId, ct))
        {
            return NotFound();
        }

        await userManagement.AssignRoleAsync(userId, tenantContext.TenantId.Value, request.RoleName, ActorId(), ct);
        return NoContent();
    }
}
