using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class InvitationsController
{
    /// <summary>
    /// List organization invitations.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers in the resolved tenant. Returns invitations of all statuses, newest first,
    /// without invitation tokens. skip is a zero-based offset and take is the maximum number of results.
    /// </remarks>
    [HttpGet]
    [Authorize]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<InvitationResponse>>> GetByTenant(
        [FromQuery] int skip = 0, [FromQuery] int take = 20, CancellationToken ct = default)
    {
        Guid tenantId = tenantContext.TenantId.Value;
        List<Invitation> invitations = await invitationRepository.GetPagedByTenantAsync(tenantId, skip, take, ct);
        List<InvitationResponse> responses = invitations.Select(MapToResponse).ToList();
        return Ok(responses);
    }
}
