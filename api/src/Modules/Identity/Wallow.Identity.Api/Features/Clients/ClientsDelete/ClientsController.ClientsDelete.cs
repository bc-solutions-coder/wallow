using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class ClientsController
{
    /// <summary>
    /// Delete an OIDC application registration.
    /// </summary>
    /// <remarks>
    /// Requires the AdminAccess permission. Deletes the application record across organizations and returns no
    /// content. Returns 404 when the record does not exist.
    /// </remarks>
    /// <param name="id">Application record ID returned by client administration, not the public OIDC clientId.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpDelete("{id}")]
    [HasPermission(PermissionType.AdminAccess)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(string id, CancellationToken ct)
    {
        object? application = await applicationManager.FindByIdAsync(id, ct);
        if (application is null)
        {
            return NotFound();
        }

        await applicationManager.DeleteAsync(application, ct);
        return NoContent();
    }
}
