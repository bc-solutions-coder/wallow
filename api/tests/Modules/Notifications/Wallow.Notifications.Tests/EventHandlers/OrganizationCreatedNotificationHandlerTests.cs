using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class OrganizationCreatedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Handle_SkipsEmail_WhenCreatorEmailIsEmpty(string? creatorEmail)
    {
        OrganizationCreatedEvent @event = new()
        {
            OrganizationId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Name = "Auto Org",
            CreatorEmail = creatorEmail!
        };

        await OrganizationCreatedNotificationHandler.Handle(@event, _delivery, TestContext.Current.CancellationToken);

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<EmailDelivery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SendsWelcomeEmailToCreator()
    {
        OrganizationCreatedEvent @event = new()
        {
            OrganizationId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Name = "Acme Corp",
            CreatorEmail = "founder@test.com"
        };

        await OrganizationCreatedNotificationHandler.Handle(@event, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "founder@test.com" &&
                request.Subject.Contains("Acme Corp") &&
                request.Body.Contains("Acme Corp")),
            Arg.Any<CancellationToken>());
    }
}
