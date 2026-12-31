using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Push;
using Wallow.Notifications.Application.Channels.Push.Commands.RegisterDevice;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushDevicesController
{
    /// <summary>
    /// Register a push device for the current user.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user in the current tenant. Web Push registrations require a browser
    /// subscription and signing key ID with no token; other platforms require a token and no subscription or
    /// signing key ID. An active token owned by another user or registered for another platform returns 409.
    /// Re-registering an owned device updates it, while an inactive registration can be claimed by a new owner.
    /// </remarks>
    [HttpPost("devices")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RegisterDevice(
        [FromBody] RegisterDeviceRequest request,
        CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result result = await bus.InvokeAsync<Result>(
            new RegisterDeviceCommand(
                new UserId(userId.Value),
                new TenantId(tenantContext.TenantId.Value),
                request.Platform,
                request.Token, request.Subscription, request.SigningKeyId),
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
