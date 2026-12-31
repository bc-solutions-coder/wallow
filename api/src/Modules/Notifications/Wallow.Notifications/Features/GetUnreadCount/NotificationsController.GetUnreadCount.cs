using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.InApp.Responses;
using Wallow.Notifications.Application.Channels.InApp.Queries.GetUnreadCount;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class NotificationsController
{
    /// <summary>
    /// Count the current user's unread notifications.
    /// </summary>
    /// <remarks>
    /// Requires NotificationRead and an authenticated user in the current tenant. Counts all unread
    /// notifications for that user, including archived or expired notifications that the history endpoint omits.
    /// Returns a count without changing read state.
    /// </remarks>
    [HttpGet("unread-count")]
    [HasPermission(PermissionType.NotificationRead)]
    [ProducesResponseType(typeof(UnreadCountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetUnreadCount(CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result<int> result = await bus.InvokeAsync<Result<int>>(
            new GetUnreadCountQuery(userId.Value), cancellationToken);

        return result.Map(count => new UnreadCountResponse(count)).ToActionResult();
    }
}
