using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Get organization security and enrollment settings.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsRead. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns MFA, passwordless
    /// login, and enrollment settings, or 404 when settings are absent from the resolved tenant.
    /// </remarks>
    [HttpGet("{id:guid}/settings")]
    [HasPermission(PermissionType.OrganizationsRead)]
    public async Task<ActionResult<OrganizationSettingsDto>> GetSettings(Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsRead, ct))
        {
            return NotFound();
        }

        OrganizationSettingsDto? settings = await orgService.GetSettingsAsync(id, ct);
        return settings is null ? NotFound() : Ok(settings);
    }
}
