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

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/organizations")]
[Authorize]
[TypeFilter(typeof(RefusePlatformSuspendedOrganizationFilter))]
[Tags("Organizations")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class OrganizationsController(
    IOrganizationService orgService,
    IMembershipReviewService membershipReview,
    ITenantContext tenantContext,
    IOrganizationAccessPolicy accessPolicy) : ControllerBase
{
    // Foreign organizations require global administration or a membership with the requested permission.
    private async Task<bool> CanAddressOrganizationAsync(Guid orgId, string requiredPermission, CancellationToken ct)
    {
        if (orgId == tenantContext.TenantId.Value || User.IsGlobalAdmin())
        {
            return true;
        }

        return Guid.TryParse(User.GetUserId(), out Guid callerId)
            && await accessPolicy.HasPermissionInOrganizationAsync(orgId, callerId, requiredPermission, ct);
    }

    private Guid ActorId() => Guid.Parse(User.GetUserId()!);

    /// <summary>
    /// List active organization members.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsRead. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns user profiles and roles
    /// for active memberships in the addressed organization.
    /// </remarks>
    [HttpGet("{id:guid}/members")]
    [HasPermission(PermissionType.OrganizationsRead)]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetMembers(Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsRead, ct))
        {
            return NotFound();
        }

        return Ok(await orgService.GetMembersAsync(id, ct));
    }

    /// <summary>
    /// Grant organization membership.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Supply an existing user ID and
    /// role name. Creates or activates the membership and adds the role, including when the existing membership is
    /// pending, denied, or suspended.
    /// </remarks>
    [HttpPost("{id:guid}/members")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> AddMember(Guid id, AddMemberRequest request, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await orgService.AddMemberAsync(id, request.UserId, request.Role, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// Remove an organization member.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Deletes the membership and
    /// revokes its access. Removing the last active owner is rejected.
    /// </remarks>
    [HttpDelete("{id:guid}/members/{userId:guid}")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveMember(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await orgService.RemoveMemberAsync(id, userId, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// List pending membership requests.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns requester profiles and
    /// request times, oldest first.
    /// </remarks>
    [HttpGet("{id:guid}/members/pending")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PendingMembershipDto>>> GetPendingMembers(
        Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        return Ok(await membershipReview.GetPendingAsync(id, ct));
    }

    /// <summary>
    /// List suspended organization members.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns suspended memberships
    /// with user profiles, ordered by most recent membership update.
    /// </remarks>
    [HttpGet("{id:guid}/members/suspended")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ReviewedMembershipDto>>> GetSuspendedMembers(
        Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        return Ok(await membershipReview.GetSuspendedAsync(id, ct));
    }

    /// <summary>
    /// List denied membership requests.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns denied memberships with
    /// requester profiles, ordered by most recent review.
    /// </remarks>
    [HttpGet("{id:guid}/members/denied")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ReviewedMembershipDto>>> GetDeniedMembers(
        Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        return Ok(await membershipReview.GetDeniedAsync(id, ct));
    }

    /// <summary>
    /// Approve a membership request.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Activates a pending membership
    /// and grants the organization default role. A membership that is not pending is rejected.
    /// </remarks>
    [HttpPost("{id:guid}/members/{userId:guid}/approve")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> ApproveMember(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await membershipReview.ApproveAsync(id, userId, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// Deny a membership request.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Marks a pending membership as
    /// denied. A membership that is not pending is rejected.
    /// </remarks>
    [HttpPost("{id:guid}/members/{userId:guid}/deny")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> DenyMember(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await membershipReview.DenyAsync(id, userId, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// Clear a membership denial.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Removes a denied membership so
    /// the user can request access again immediately. This does not grant access.
    /// </remarks>
    [HttpDelete("{id:guid}/members/{userId:guid}/denial")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> ClearDenial(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await membershipReview.ClearDenialAsync(id, userId, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// Suspend an organization member.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Suspends an active membership
    /// and revokes its access while retaining its roles. Suspending the last active owner is rejected.
    /// </remarks>
    [HttpPost("{id:guid}/members/{userId:guid}/suspend")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> SuspendMember(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await membershipReview.SuspendAsync(id, userId, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// Reinstate a suspended member.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Reactivates a suspended
    /// membership with its retained roles. Revoked tokens remain revoked.
    /// </remarks>
    [HttpPost("{id:guid}/members/{userId:guid}/reinstate")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> ReinstateMember(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await membershipReview.ReinstateAsync(id, userId, ActorId(), ct);
        return NoContent();
    }

    /// <summary>
    /// Leave an organization.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated member, without a management permission. Removes the caller membership and revokes
    /// access to that organization. Leaving as the last active owner is rejected, and platform suspension prevents
    /// this action for non-global administrators.
    /// </remarks>
    [HttpPost("{id:guid}/leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> Leave(Guid id, CancellationToken ct)
    {
        await membershipReview.LeaveAsync(id, ActorId(), ct);
        return NoContent();
    }
}
