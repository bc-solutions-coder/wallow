using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.InApp.Responses;
using Wallow.Notifications.Application.Channels.InApp.DTOs;
using Wallow.Notifications.Application.Channels.InApp.Queries.GetUserNotifications;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class NotificationsController
{
    /// <summary>
    /// List the current user's notification history.
    /// </summary>
    /// <remarks>
    /// Requires NotificationRead and an authenticated user in the current tenant. Returns a page ordered newest
    /// first, excluding archived and expired notifications. Pagination metadata includes the total matching
    /// count and whether adjacent pages exist.
    /// </remarks>
    /// <param name="pageNumber">One-based page number; defaults to 1.</param>
    /// <param name="pageSize">Number of notifications per page; defaults to 20.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet]
    [HasPermission(PermissionType.NotificationRead)]
    [ProducesResponseType(typeof(PagedNotificationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetNotifications(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result<PagedResult<NotificationDto>> result = await bus.InvokeAsync<Result<PagedResult<NotificationDto>>>(
            new GetUserNotificationsQuery(userId.Value, pageNumber, pageSize), cancellationToken);

        return result.Map(paged => new PagedNotificationResponse(
            paged.Items.Select(ToResponse).ToList(),
            paged.TotalCount,
            paged.Page,
            paged.PageSize,
            paged.TotalPages,
            paged.HasPreviousPage,
            paged.HasNextPage))
            .ToActionResult();
    }
}
