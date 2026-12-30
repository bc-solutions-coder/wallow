using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Api.Controllers;

public partial class SetupController
{
    /// <summary>
    /// Check whether administrator setup is required.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Setup remains open until an active organization membership has a role
    /// granting AdminAccess. While setup is open, the response includes an organization name only when exactly one
    /// organization exists.
    /// </remarks>
    [HttpGet("status")]
    [ProducesResponseType(typeof(SetupStatusResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SetupStatusResponse>> GetStatus(CancellationToken ct)
    {
        bool setupRequired = await messageBus.InvokeAsync<bool>(new IsSetupRequiredQuery(), ct);
        if (!setupRequired)
        {
            return Ok(new SetupStatusResponse(SetupRequired: false));
        }

        // Offer a name only while setup is open and exactly one organization exists.
        IReadOnlyList<OrganizationDto> organizations = await organizationService.GetOrganizationsAsync(max: 2, ct: ct);
        string? organizationName = organizations.Count == 1 ? organizations[0].Name : null;

        return Ok(new SetupStatusResponse(SetupRequired: true, organizationName));
    }
}
