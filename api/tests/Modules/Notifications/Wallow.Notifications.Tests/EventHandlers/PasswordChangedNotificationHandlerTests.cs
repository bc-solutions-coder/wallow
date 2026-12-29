using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class PasswordChangedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    [Fact]
    public async Task Handle_RendersPasswordChangedTemplateWithCorrectModel()
    {
        PasswordChangedEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            FirstName = "Alice"
        };

        _templateService.RenderAsync("passwordchanged", Arg.Any<object>(), Arg.Any<CancellationToken>()).Returns("Your password has been changed.");

        await PasswordChangedNotificationHandler.Handle(@event, _delivery, _templateService, TestContext.Current.CancellationToken);

        await _templateService.Received(1).RenderAsync("passwordchanged", Arg.Is<object>(model =>
                model.GetType().GetProperty("Email")!.GetValue(model)!.ToString() == "user@test.com" &&
                model.GetType().GetProperty("FirstName")!.GetValue(model)!.ToString() == "Alice"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SendsEmailWithRenderedBodyAndCorrectSubject()
    {
        PasswordChangedEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            FirstName = "Alice"
        };

        _templateService.RenderAsync("passwordchanged", Arg.Any<object>(), Arg.Any<CancellationToken>()).Returns("Your password has been changed.");

        await PasswordChangedNotificationHandler.Handle(@event, _delivery, _templateService, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "user@test.com" &&
                request.Subject == "Your Password Has Been Changed" &&
                request.Body == "Your password has been changed."),
            Arg.Any<CancellationToken>());
    }
}
