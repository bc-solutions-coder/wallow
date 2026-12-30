using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Api.Controllers;

public partial class UsersController
{
    /// <summary>
    /// Search user accounts.
    /// </summary>
    /// <remarks>
    /// Requires UsersRead in the resolved tenant. Searches the global user directory by email, first name, or last
    /// name, ordered by email; displayed roles come only from active memberships in the resolved tenant. first is a
    /// zero-based offset and max is the page size; the response includes total count and page metadata.
    /// </remarks>
    [HttpGet]
    [HasPermission(PermissionType.UsersRead)]
    public async Task<ActionResult<PagedResult<UserDto>>> GetUsers(
        [FromQuery] string? search,
        [FromQuery] int first = 0,
        [FromQuery] int max = 20,
        CancellationToken ct = default)
    {
        Guid tenantId = tenantContext.TenantId.Value;
        UserSearchPageResult result = await userQueryService.SearchUsersAsync(tenantId, search, first, max, ct);

        IReadOnlyList<UserDto> items = result.Items
            .Select(u => new UserDto(u.Id, u.Email, u.FirstName, u.LastName, u.IsActive, u.Roles))
            .ToList();

        return Ok(new PagedResult<UserDto>(items, result.TotalCount, result.Page, result.PageSize));
    }
}
