using FluentValidation.TestHelper;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Application.Channels.Push.Commands.RegisterDevice;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Application.Commands.Push;

public class RegisterDeviceValidatorTests
{
    private readonly RegisterDeviceValidator _validator = new(Substitute.For<IManagedPushQueue>());

    [Fact]
    public void ManagedRegistrationRequiresTheGatewayTokenForm()
    {
        IManagedPushQueue queue = Substitute.For<IManagedPushQueue>();
        queue.Enabled.Returns(true);
        RegisterDeviceValidator validator = new(queue);
        RegisterDeviceCommand command = new(UserId.New(), TenantId.New(), PushPlatform.Fcm, "device-token");
        validator.TestValidate(command).ShouldHaveValidationErrorFor(x => x.Token);
        validator.TestValidate(command with { Token = "fcm:" + new string('x', 1021) }).ShouldHaveValidationErrorFor(x => x.Token);
        validator.TestValidate(command with { Token = "fcm:" + new string('x', 1020) }).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Should_Not_Have_Error_When_ValidCommand()
    {
        RegisterDeviceCommand command = new(new UserId(Guid.NewGuid()), TenantId.New(), PushPlatform.Fcm, "device-token");
        TestValidationResult<RegisterDeviceCommand> result = _validator.TestValidate(command);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Theory]
    [InlineData(PushPlatform.Fcm, "/topics/staff")]
    [InlineData(PushPlatform.Fcm, "#staff")]
    [InlineData(PushPlatform.Fcm, "a:b,c:d")]
    [InlineData(PushPlatform.Fcm, "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData(PushPlatform.Apns, "one:two")]
    public void InvalidNativeTargetIsRejected(PushPlatform platform, string token)
    {
        RegisterDeviceCommand command = new(UserId.New(), TenantId.New(), platform, token);
        _validator.TestValidate(command).ShouldHaveValidationErrorFor(x => x.Token);
    }

    [Fact]
    public void Should_Have_Error_When_TokenIsEmpty()
    {
        RegisterDeviceCommand command = new(new UserId(Guid.NewGuid()), TenantId.New(), PushPlatform.Fcm, string.Empty);
        TestValidationResult<RegisterDeviceCommand> result = _validator.TestValidate(command);
        result.ShouldHaveValidationErrorFor(x => x.Token);
    }
}
