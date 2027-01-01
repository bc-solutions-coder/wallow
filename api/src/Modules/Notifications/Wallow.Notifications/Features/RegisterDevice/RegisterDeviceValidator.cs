using FluentValidation;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Application.Channels.Push.Commands.RegisterDevice;

public sealed class RegisterDeviceValidator : AbstractValidator<RegisterDeviceCommand>
{
    public RegisterDeviceValidator(IManagedPushQueue push)
    {
        RuleFor(x => x.Token)
            .Must((command, token) => NativePushToken.IsValid(command.Platform, token, push.Enabled))
            .WithMessage("A single registration token for the selected platform is required.")
            .When(x => x.Platform != PushPlatform.WebPush);
        RuleFor(x => x.Token).Null().When(x => x.Platform == PushPlatform.WebPush);
        RuleFor(x => x.Subscription).NotNull().When(x => x.Platform == PushPlatform.WebPush);
        RuleFor(x => x.SigningKeyId).NotEmpty().MaximumLength(100).When(x => x.Platform == PushPlatform.WebPush);
        RuleFor(x => x.Subscription).Null().When(x => x.Platform != PushPlatform.WebPush);
        RuleFor(x => x.SigningKeyId).Null().When(x => x.Platform != PushPlatform.WebPush);

        RuleFor(x => x.Platform)
            .IsInEnum().WithMessage("Invalid push platform");
    }
}
