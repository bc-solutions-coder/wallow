using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class UserRegisteredNotificationHandlerTests
{
    private readonly ISmsDeliveryService _delivery = Substitute.For<ISmsDeliveryService>();
    private readonly IConfiguration _configuration;

    public UserRegisteredNotificationHandlerTests()
    {
        _configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Branding:AppName"] = "TestApp"
            })
            .Build();
    }

    [Fact]
    public async Task Handle_WithPhoneNumber_SendsWelcomeSms()
    {
        UserRegisteredEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            FirstName = "John",
            LastName = "Doe",
            PhoneNumber = "+1234567890"
        };

        await UserRegisteredNotificationHandler.Handle(@event, _delivery, _configuration, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<SmsDelivery>(request =>
                request.To == "+1234567890" &&
                request.Body.Contains("John") &&
                request.Body.Contains("TestApp")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithoutPhoneNumber_DoesNotSendSms()
    {
        UserRegisteredEvent @event = new()
        {
            UserId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "user@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        await UserRegisteredNotificationHandler.Handle(@event, _delivery, _configuration, TestContext.Current.CancellationToken);

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<SmsDelivery>(),
            Arg.Any<CancellationToken>());
    }
}
