using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Push;
using Wallow.Notifications.Application.Channels.Push.DTOs;
using Wallow.Notifications.Application.Channels.Push.Queries.GetUserDevices;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushDevicesController
{
    /// <summary>
    /// List the current user's active push devices.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user in the current tenant. Returns active registrations owned by that user,
    /// including platform, token, registration ID, and Web Push signing key ID where applicable. Inactive
    /// registrations are excluded.
    /// </remarks>
    [HttpGet("devices")]
    [ProducesResponseType(typeof(List<DeviceRegistrationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetUserDevices(CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result<IReadOnlyList<DeviceRegistrationDto>> result = await bus.InvokeAsync<Result<IReadOnlyList<DeviceRegistrationDto>>>(
            new GetUserDevicesQuery(userId.Value),
            cancellationToken);

        return result.Map(devices => devices.Select(ToResponse).ToList()).ToActionResult();
    }
}
