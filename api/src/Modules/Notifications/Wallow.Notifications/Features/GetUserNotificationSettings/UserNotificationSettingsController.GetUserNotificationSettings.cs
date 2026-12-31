using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Preferences;
using Wallow.Notifications.Application.Channels.Preferences.DTOs;
using Wallow.Notifications.Application.Channels.Preferences.Queries.GetUserNotificationSettings;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class UserNotificationSettingsController
{
    /// <summary>
    /// Get the current user's notification preferences.
    /// </summary>
    /// <remarks>
    /// Requires EmailPreferenceManage and an authenticated user in the current tenant. Returns stored
    /// preferences grouped by channel, with each channel's overall enabled state and per-type overrides.
    /// Channels without stored preferences are omitted; delivery defaults to enabled when no preference disables
    /// it.
    /// </remarks>
    [HttpGet]
    [HasPermission(PermissionType.EmailPreferenceManage)]
    [ProducesResponseType(typeof(UserNotificationSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetUserNotificationSettings(CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Result<UserNotificationSettingsDto> result = await bus.InvokeAsync<Result<UserNotificationSettingsDto>>(
            new GetUserNotificationSettingsQuery(userId.Value), cancellationToken);

        return result.Map(ToResponse).ToActionResult();
    }
}
