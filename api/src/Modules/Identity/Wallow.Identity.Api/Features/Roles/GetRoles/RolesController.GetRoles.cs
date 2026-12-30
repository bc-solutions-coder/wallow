using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class RolesController
{
    /// <summary>
    /// List available roles.
    /// </summary>
    /// <remarks>
    /// Requires RolesRead in the resolved tenant. Returns names from the global role catalog, rather than the caller
    /// role assignments.
    /// </remarks>
    [HttpGet]
    [HasPermission(PermissionType.RolesRead)]
    [ProducesResponseType(typeof(IReadOnlyList<RoleResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult> GetRoles(CancellationToken ct)
    {
        List<WallowRole> roles = await roleManager.Roles.ToListAsync(ct);
        List<object> result = roles.Select(r => new { r.Name } as object).ToList();
        return Ok(result);
    }
}
