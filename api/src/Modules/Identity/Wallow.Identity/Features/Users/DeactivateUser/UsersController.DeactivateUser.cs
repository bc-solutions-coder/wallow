using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class UsersController
{
    /// <summary>
    /// Lock a member user account.
    /// </summary>
    /// <remarks>
    /// Requires UsersUpdate and an active membership for the target user in the resolved tenant. Locks the account
    /// indefinitely and revokes the user access across organizations. A missing membership returns 404.
    /// </remarks>
    [HttpPost("{id:guid}/deactivate")]
    [HasPermission(PermissionType.UsersUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeactivateUser(Guid id, CancellationToken ct)
    {
        if (!await UserBelongsToTenantAsync(id, ct))
        {
            return NotFound();
        }

        await userManagement.DeactivateUserAsync(id, ct);
        return NoContent();
    }
}
