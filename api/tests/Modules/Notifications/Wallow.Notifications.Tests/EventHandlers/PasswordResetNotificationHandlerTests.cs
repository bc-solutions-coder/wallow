using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class PasswordResetNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    [Fact]
    public async Task Handle_SendsCriticalPasswordResetEmail()
    {
        PasswordResetRequestedEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            ResetToken = "reset-token-123",
            ResetUrl = "http://localhost/reset?token=reset-token-123"
        };

        _templateService.RenderAsync("passwordreset", Arg.Any<object>(), Arg.Any<CancellationToken>()).Returns("Reset your password at http://localhost/reset?token=reset-token-123");

        await PasswordResetNotificationHandler.Handle(@event, _delivery, _templateService, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "user@test.com" &&
                request.Subject == "Password Reset Request" &&
                request.Body.Contains("reset-token-123")),
            Arg.Any<CancellationToken>());
    }
}
