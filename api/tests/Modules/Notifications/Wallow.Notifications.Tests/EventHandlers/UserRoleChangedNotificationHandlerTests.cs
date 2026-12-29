using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class UserRoleChangedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();

    [Fact]
    public async Task Handle_SendsRoleChangeEmailToUser()
    {
        UserRoleChangedEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            OldRole = "Member",
            NewRole = "Admin"
        };

        await UserRoleChangedNotificationHandler.Handle(@event, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "user@test.com" &&
                request.Subject.Contains("Role Has Been Updated") &&
                request.Body.Contains("Member") &&
                request.Body.Contains("Admin")),
            Arg.Any<CancellationToken>());
    }
}
