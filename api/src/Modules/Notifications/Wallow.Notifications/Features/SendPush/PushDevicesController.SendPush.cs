using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Push;
using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushDevicesController
{
    /// <summary>
    /// Send a push notification to the current user.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user in the current tenant and targets only that user's eligible active
    /// devices. Delivery is queued; a successful response does not confirm device receipt and also covers
    /// disabled preferences or no registered devices. Returns 409 when registered devices exist but none has an
    /// available Web Push key. ClickPath, when supplied, must be a local absolute path such as /notifications.
    /// </remarks>
    [HttpPost("send")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SendPush(
        [FromBody] SendPushRequest request,
        CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result result = await bus.InvokeAsync<Result>(
            new SendPushCommand(
                new UserId(userId.Value),
                new TenantId(tenantContext.TenantId.Value),
                request.Title,
                request.Body,
                request.NotificationType, request.ClickPath)
            { Managed = managedQueue.Enabled },
            cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
