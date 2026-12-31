using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;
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
        IReadOnlyList<string?> names = await roleCatalog.GetNamesAsync(ct);
        return Ok(names.Select(name => new RoleResponse(name)).ToArray());
    }
}
