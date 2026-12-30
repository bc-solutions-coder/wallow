using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Look up the organization associated with an OIDC client.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Returns the client tenantId and organization name, or a not-found problem
    /// for an unknown client. An existing client without a valid tenant binding returns the empty GUID and no
    /// organization name.
    /// </remarks>
    /// <param name="clientId">The public OIDC client identifier, not the application record ID.</param>
    [HttpGet("client-tenant/{clientId}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ClientTenantResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetClientTenant(string clientId)
    {
        ClientTenantInfo? tenantInfo = await clientTenantResolver.ResolveAsync(clientId);
        if (tenantInfo is null)
        {
            return this.Problem(SharedErrors.NotFound);
        }

        return Ok(new { tenantId = tenantInfo.TenantId, orgName = tenantInfo.TenantName });
    }
}
