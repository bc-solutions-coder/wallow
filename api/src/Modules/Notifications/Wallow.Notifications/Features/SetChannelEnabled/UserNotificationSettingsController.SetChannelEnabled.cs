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
    /// Enable or disable a notification channel.
    /// </summary>
    /// <remarks>
    /// Requires EmailPreferenceManage and applies to the authenticated user in the current tenant. Creates or
    /// replaces the channel-wide preference without removing per-type preferences. Disabling the channel
    /// overrides all of its per-type settings; enabling it leaves individually disabled types disabled.
    /// </remarks>
    [HttpPut("channel")]
    [HasPermission(PermissionType.EmailPreferenceManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SetChannelEnabled(
        [FromBody] SetChannelEnabledRequest request,
        CancellationToken cancellationToken)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        SetChannelEnabledCommand command = new(userId.Value, request.ChannelType, request.IsEnabled);

        Result result = await bus.InvokeAsync<Result>(command, cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return NoContent();
    }
}
