using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class UsersController
{
    /// <summary>
    /// Create a user and organization membership.
    /// </summary>
    /// <remarks>
    /// Requires UsersCreate in the resolved tenant. Creates an account with the supplied email and profile,
    /// optionally sets a password, and enrolls the user with the user role. Returns the created account and its URL.
    /// </remarks>
    [HttpPost]
    [HasPermission(PermissionType.UsersCreate)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    public async Task<ActionResult> CreateUser(CreateUserRequest request, CancellationToken ct)
    {
        Guid userId = await userManagement.CreateUserAsync(
            request.Email,
            request.FirstName,
            request.LastName,
            request.Password,
            ct);

        Guid tenantId = tenantContext.TenantId.Value;
        await organizationService.AddMemberAsync(tenantId, userId, "user", ActorId(), ct);

        UserDto? user = await userManagement.GetUserByIdAsync(userId, ct);
        return CreatedAtAction(nameof(GetUserById), new { id = userId }, user);
    }
}
