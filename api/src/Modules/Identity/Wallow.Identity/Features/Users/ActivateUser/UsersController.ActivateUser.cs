using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class UsersController
{
    /// <summary>
    /// Unlock a member user account.
    /// </summary>
    /// <remarks>
    /// Requires UsersUpdate and an active membership for the target user in the resolved tenant. Clears the account
    /// lockout across organizations. Previously revoked tokens remain revoked; a missing membership returns 404.
    /// </remarks>
    [HttpPost("{id:guid}/activate")]
    [HasPermission(PermissionType.UsersUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ActivateUser(Guid id, CancellationToken ct)
    {
        if (!await UserBelongsToTenantAsync(id, ct))
        {
            return NotFound();
        }

        await userManagement.ActivateUserAsync(id, ct);
        return NoContent();
    }
}
