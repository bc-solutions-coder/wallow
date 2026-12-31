using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class RolesController
{
    /// <summary>
    /// Get permissions for a role.
    /// </summary>
    /// <remarks>
    /// Requires RolesRead in the resolved tenant. Returns permission names from the platform role mapping for
    /// roleName. An unknown role returns an empty list.
    /// </remarks>
    [HttpGet("{roleName}/permissions")]
    [HasPermission(PermissionType.RolesRead)]
    [ProducesResponseType(typeof(IReadOnlyList<string>), StatusCodes.Status200OK)]
    public ActionResult GetRolePermissions(string roleName)
    {
        IReadOnlyCollection<string> permissions = rolePermissionLookup.GetPermissions(new[] { roleName });
        return Ok(permissions);
    }
}
