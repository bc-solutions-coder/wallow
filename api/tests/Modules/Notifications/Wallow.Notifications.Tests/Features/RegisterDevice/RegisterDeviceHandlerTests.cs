using Wallow.Notifications.Application.Channels.Push.Commands.RegisterDevice;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Tests.Application.Commands.Push;

public class RegisterDeviceHandlerTests
{
    private readonly IDeviceRegistrationRepository _deviceRegistrationRepository = Substitute.For<IDeviceRegistrationRepository>();
    private readonly TimeProvider _timeProvider = Substitute.For<TimeProvider>();
    private readonly RegisterDeviceHandler _handler;

    public RegisterDeviceHandlerTests()
    {
        _deviceRegistrationRepository.RegisterAsync(Arg.Any<DeviceRegistration>(), Arg.Any<CancellationToken>()).Returns(true);
        _timeProvider.GetUtcNow().Returns(DateTimeOffset.UtcNow);
        _handler = new RegisterDeviceHandler(_deviceRegistrationRepository, _timeProvider, Substitute.For<IWebPushConfiguration>());
    }

    [Fact]
    public async Task Handle_WithValidCommand_RegistersDeviceAndSaves()
    {
        RegisterDeviceCommand command = new(
            new UserId(Guid.NewGuid()),
            TenantId.New(),
            PushPlatform.Fcm,
            "device-token-abc123");

        Result result = await _handler.Handle(command, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _deviceRegistrationRepository.Received(1).RegisterAsync(Arg.Any<DeviceRegistration>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WithApnsPlatform_RegistersDeviceWithCorrectPlatform()
    {
        UserId userId = new(Guid.NewGuid());
        RegisterDeviceCommand command = new(userId, TenantId.New(), PushPlatform.Apns, "ios-token");

        await _handler.Handle(command, CancellationToken.None);

        await _deviceRegistrationRepository.Received(1).RegisterAsync(
            Arg.Is<DeviceRegistration>(d => d.Platform == PushPlatform.Apns && d.Token == "ios-token"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RepeatWebSubscriptionCannotUndoRemovalDuringKeyValidation()
    {
        UserId user = UserId.New();
        TenantId tenant = TenantId.New();
        WebPushSubscription subscription = new("https://push.example.com/test", new("p256dh", "auth"));
        DeviceRegistration original = DeviceRegistration.RegisterWebPush(user, tenant, subscription, "retained", DateTimeOffset.UtcNow);
        _deviceRegistrationRepository.GetActiveByUserAsync(user, Arg.Any<CancellationToken>()).Returns([original]);
        IWebPushConfiguration configuration = Substitute.For<IWebPushConfiguration>();
        configuration.CanRegisterAsync(subscription, "retained", true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            original.Deactivate();
            return true;
        });
        RegisterDeviceHandler handler = new(_deviceRegistrationRepository, _timeProvider, configuration);
        await handler.Handle(new(user, tenant, PushPlatform.WebPush, null, subscription, "retained"), TestContext.Current.CancellationToken);
        original.IsActive.Should().BeFalse();
        await _deviceRegistrationRepository.DidNotReceive().RegisterAsync(Arg.Any<DeviceRegistration>(), Arg.Any<CancellationToken>());
    }
}
