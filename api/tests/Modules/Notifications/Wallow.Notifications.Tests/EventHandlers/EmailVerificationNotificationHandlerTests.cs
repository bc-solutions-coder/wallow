using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class EmailVerificationNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    [Fact]
    public async Task Handle_RendersTemplateAndSendsVerificationEmail()
    {
        EmailVerificationRequestedEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            FirstName = "John",
            VerifyUrl = "http://localhost/verify?token=abc123"
        };

        string renderedHtml = "<p>Hi John, verify at http://localhost/verify?token=abc123</p>";
        _templateService.RenderAsync("emailverification", Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(renderedHtml);

        await EmailVerificationNotificationHandler.Handle(@event, _templateService, _delivery, TestContext.Current.CancellationToken);

        await _templateService.Received(1).RenderAsync("emailverification", Arg.Any<object>(), Arg.Any<CancellationToken>());

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "user@test.com" &&
                request.Subject == "Verify your email address" &&
                request.Body == renderedHtml),
            Arg.Any<CancellationToken>());
    }
}
