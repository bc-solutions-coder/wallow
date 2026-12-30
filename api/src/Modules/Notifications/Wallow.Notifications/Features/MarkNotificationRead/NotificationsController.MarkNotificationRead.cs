using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Application.Channels.InApp.Commands.MarkNotificationRead;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class NotificationsController
{
    /// <summary>
    /// Mark a notification as read.
    /// </summary>
    /// <remarks>
    /// Requires NotificationRead and ownership of the notification in the current tenant. Records the current
    /// read time and returns no content, updating the timestamp even for an already read notification. Returns
    /// 404 for an unknown notification and an access-denied error for another user's notification.
    /// </remarks>
    [HttpPost("{id:guid}/read")]
    [HasPermission(PermissionType.NotificationRead)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result result = await bus.InvokeAsync<Result>(
            new MarkNotificationReadCommand(id, userId.Value), cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
