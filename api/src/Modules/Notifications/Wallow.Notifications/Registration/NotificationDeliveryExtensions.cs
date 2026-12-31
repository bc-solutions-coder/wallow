using Wallow.Notifications.Application.EventHandlers;
using Wolverine;

namespace Wallow.Notifications.Infrastructure.Extensions;

public static class NotificationDeliveryExtensions
{
    public static void ConfigureNotificationDelivery(this WolverineOptions options)
    {
        // Separated handlers have one local queue each. Wolverine 7 keys these queues
        // by the lower-case handler type name, independently of the message namespace.
        Type[] receivers =
        [
            typeof(InquirySubmittedInAppHandler),
            typeof(InquirySubmittedNotificationHandler),
            typeof(InquirySubmittedSseHandler),
            typeof(InquiryStatusChangedNotificationHandler),
            typeof(InquiryStatusChangedSseHandler),
            typeof(InquiryCommentAddedInAppHandler),
            typeof(InquiryCommentAddedNotificationHandler),
            typeof(InquiryCommentAddedSseHandler),
            typeof(AccessRequestedNotificationHandler),
            typeof(ClientPlatformSuspendedNotificationHandler),
            typeof(EmailVerificationNotificationHandler),
            typeof(EmailVerifiedNotificationHandler),
            typeof(InvitationCreatedNotificationHandler),
            typeof(MagicLinkRequestedNotificationHandler),
            typeof(OrganizationCreatedNotificationHandler),
            typeof(OrganizationDeletedNotificationHandler),
            typeof(OrganizationMemberAddedNotificationHandler),
            typeof(OrganizationMemberRemovedNotificationHandler),
            typeof(OrganizationPlatformSuspendedNotificationHandler),
            typeof(OtpCodeRequestedNotificationHandler),
            typeof(PasswordChangedNotificationHandler),
            typeof(PasswordResetNotificationHandler),
            typeof(UserRegisteredNotificationHandler),
            typeof(UserRoleChangedNotificationHandler)
        ];

        foreach (Type receiver in receivers)
        {
            options.LocalQueue(receiver.FullName!.ToLowerInvariant()).UseDurableInbox();
        }
    }
}
