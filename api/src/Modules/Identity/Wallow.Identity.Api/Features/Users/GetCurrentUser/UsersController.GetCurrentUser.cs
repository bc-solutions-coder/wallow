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
    /// Get the authenticated user profile.
    /// </summary>
    /// <remarks>
    /// Requires authentication without an organization context or management permission. Returns profile fields,
    /// roles, permissions, and global administrator status from the current authentication claims.
    /// </remarks>
    [HttpGet("me")]
    [AllowWithoutOrganization]
    public ActionResult<CurrentUserResponse> GetCurrentUser()
    {
        return Ok(new CurrentUserResponse
        {
            Id = Guid.Parse(User.GetUserId()!),
            Email = User.GetEmail() ?? string.Empty,
            FirstName = User.GetFirstName() ?? string.Empty,
            LastName = User.GetLastName() ?? string.Empty,
            Roles = User.GetRoles().ToList(),
            Permissions = User.GetPermissions().ToList(),
            IsGlobalAdmin = User.IsGlobalAdmin()
        });
    }
}
