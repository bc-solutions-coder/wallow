using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Preferences;
using Wallow.Notifications.Application.Channels.Preferences.Commands.SetChannelEnabled;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class UserNotificationSettingsController
{
    /// <summary>
    /// Enable or disable a notification type on a channel.
    /// </summary>
    /// <remarks>
    /// Requires EmailPreferenceManage and applies to the authenticated user in the current tenant. Creates or
    /// replaces the preference for the specified channel and notification type. Enabling a type does not
    /// override a disabled channel; the notification type * addresses the channel-wide preference.
    /// </remarks>
    [HttpPut("type")]
    [HasPermission(PermissionType.EmailPreferenceManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SetNotificationTypeEnabled(
        [FromBody] SetNotificationTypeEnabledRequest request,
        CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        SetChannelEnabledCommand command = new(
            userId.Value,
            request.ChannelType,
            request.IsEnabled,
            request.NotificationType);

        Result result = await bus.InvokeAsync<Result>(command, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
