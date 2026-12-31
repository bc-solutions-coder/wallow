using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Application.Channels.Push.Commands.DeregisterDevice;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushDevicesController
{
    /// <summary>
    /// Deactivate a push device.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user who owns the registration in the current tenant. Stops future delivery to
    /// that registration and removes it from the active device list. Returns no content for an owned
    /// registration, including one already inactive, or 404 for an unknown or foreign registration.
    /// </remarks>
    [HttpDelete("devices/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> DeregisterDevice(Guid id, CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result result = await bus.InvokeAsync<Result>(
            new DeregisterDeviceCommand(new DeviceRegistrationId(id), new UserId(userId.Value)),
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
