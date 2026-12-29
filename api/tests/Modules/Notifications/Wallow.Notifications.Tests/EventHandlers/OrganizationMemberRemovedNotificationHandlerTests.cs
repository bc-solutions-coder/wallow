using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class OrganizationMemberRemovedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();

    [Fact]
    public async Task Handle_SendsRemovalEmailToMember()
    {
        Guid organizationId = Guid.NewGuid();

        OrganizationMemberRemovedEvent @event = new()
        {
            OrganizationId = organizationId,
            TenantId = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Email = "removed@test.com"
        };

        await OrganizationMemberRemovedNotificationHandler.Handle(@event, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "removed@test.com" &&
                request.Subject.Contains("removed from an organization") &&
                request.Body.Contains(organizationId.ToString())),
            Arg.Any<CancellationToken>());
    }
}
