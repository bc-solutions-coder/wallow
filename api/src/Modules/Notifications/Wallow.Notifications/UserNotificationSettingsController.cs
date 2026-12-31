using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Preferences;
using Wallow.Notifications.Application.Channels.Preferences.DTOs;
using Wallow.Notifications.Application.Preferences.DTOs;
using Wallow.Shared.Kernel.Services;
using Wolverine;

namespace Wallow.Notifications.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/notification-settings")]
[Authorize]
[Tags("Notification Settings")]
[Produces("application/json")]
[Consumes("application/json")]
public partial class UserNotificationSettingsController(IMessageBus bus, ICurrentUserService currentUserService) : ControllerBase
{
    private static UserNotificationSettingsResponse ToResponse(UserNotificationSettingsDto dto) =>
        new(dto.UserId, dto.ChannelSettings.Select(ToChannelResponse).ToList());

    private static ChannelSettingResponse ToChannelResponse(ChannelSettingDto dto) =>
        new(dto.ChannelType, dto.IsGloballyEnabled, dto.TypePreferences.Select(ToPrefResponse).ToList());

    private static ChannelPreferenceResponse ToPrefResponse(ChannelPreferenceDto dto) =>
        new(dto.Id, dto.ChannelType, dto.NotificationType, dto.IsEnabled, dto.CreatedAt, dto.UpdatedAt);
}
