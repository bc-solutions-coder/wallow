using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;

namespace Wallow.Notifications.Tests.EventHandlers;

public class UserRegisteredNotificationHandlerTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(null, true)]
    [InlineData("+12025550123", true)]
    public async Task Handle_PassesOriginalRegistrationAndIndependentTenantToPolicy(string? phone, bool stamped)
    {
        IWelcomeSmsQueue queue = Substitute.For<IWelcomeSmsQueue>();
        UserRegisteredEvent registration = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@example.org",
            FirstName = "John",
            LastName = "Doe",
            PhoneNumber = phone
        };
        Guid? source = stamped ? Guid.NewGuid() : null;
        Envelope envelope = new();
        if (source.HasValue)
        {
            envelope.Headers["X-Tenant-Id"] = source.Value.ToString();
        }

        await UserRegisteredNotificationHandler.Handle(registration, envelope, queue, TestContext.Current.CancellationToken);

        await queue.Received(1).ReceiveAsync(registration, source, TestContext.Current.CancellationToken);
    }
}
