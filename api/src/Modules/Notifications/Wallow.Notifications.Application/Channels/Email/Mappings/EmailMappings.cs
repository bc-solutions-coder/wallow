using Wallow.Notifications.Application.Channels.Email.DTOs;
using Wallow.Notifications.Domain.Channels.Email.Entities;

namespace Wallow.Notifications.Application.Channels.Email.Mappings;

public static class EmailMappings
{
    public static EmailPreferenceDto ToDto(this EmailPreference preference)
    {
        return new EmailPreferenceDto(
            preference.Id.Value,
            preference.UserId,
            preference.NotificationType,
            preference.IsEnabled,
            preference.CreatedAt,
            preference.UpdatedAt);
    }
}
