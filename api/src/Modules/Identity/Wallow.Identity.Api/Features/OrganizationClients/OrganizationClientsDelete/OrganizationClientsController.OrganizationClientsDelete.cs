using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Helpers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Configuration;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>
    /// Delete an organization client.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Revokes access and deletes the
    /// client and its authorizations, then requests branding cleanup. A missing client or one owned by another
    /// organization returns 404.
    /// </remarks>
    [HttpDelete("{clientId}")]
    [EnableRateLimiting("registration")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid orgId, string clientId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct))
        {
            return NotFound();
        }

        if (!await clients.DeleteAsync(orgId, clientId, Actor(), ct))
        {
            return NotFound();
        }

        return NoContent();
    }
}
