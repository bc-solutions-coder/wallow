using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Api.Controllers;

public sealed record SetTenantPushEnabledRequest(
    PushPlatform Platform,
    bool IsEnabled);
