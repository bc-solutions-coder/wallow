using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Application.Channels.InApp.Commands.MarkAllNotificationsRead;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class NotificationsController
{
    /// <summary>
    /// Mark all of the current user's notifications as read.
    /// </summary>
    /// <remarks>
    /// Requires NotificationRead and an authenticated user in the current tenant. Marks every unread
    /// notification for that user as read, including archived or expired notifications and notifications outside
    /// the current history page. Returns no content, including when there are no unread notifications.
    /// </remarks>
    [HttpPost("read-all")]
    [HasPermission(PermissionType.NotificationRead)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result result = await bus.InvokeAsync<Result>(
            new MarkAllNotificationsReadCommand(userId.Value), cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
