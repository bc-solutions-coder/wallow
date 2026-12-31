using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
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
}
