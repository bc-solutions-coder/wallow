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
    /// Find the resolved tenant organization.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsRead. Filters the resolved tenant by name before applying the offset and limit.
    /// </remarks>
    [HttpGet]
    [HasPermission(PermissionType.OrganizationsRead)]
    public async Task<ActionResult<IReadOnlyList<OrganizationDto>>> GetAll(
        [FromQuery] string? search, [FromQuery] int first = 0, [FromQuery] int max = 20,
        CancellationToken ct = default)
    {
        OrganizationDto? tenant = await orgService.GetOrganizationByIdAsync(tenantContext.TenantId.Value, ct);
        if (tenant is null || first > 0 || max <= 0 ||
            (!string.IsNullOrWhiteSpace(search) && !tenant.Name.Contains(search, StringComparison.Ordinal)))
        {
            return Ok(Array.Empty<OrganizationDto>());
        }

        return Ok(new[] { tenant });
    }
}
