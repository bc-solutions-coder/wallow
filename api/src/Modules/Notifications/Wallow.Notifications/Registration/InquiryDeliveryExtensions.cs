using Wallow.Notifications.Application.EventHandlers;
using Wolverine;

namespace Wallow.Notifications.Infrastructure.Extensions;

public static class InquiryDeliveryExtensions
{
    public static void ConfigureInquiryDelivery(this WolverineOptions options)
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
            typeof(InquiryCommentAddedSseHandler)
        ];

        foreach (Type receiver in receivers)
        {
            options.LocalQueue(receiver.FullName!.ToLowerInvariant()).UseDurableInbox();
        }
    }
}
