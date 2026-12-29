using FluentValidation;

namespace Wallow.Notifications.Application.Channels.InApp.Delivery;

public sealed class InAppNotificationValidator : AbstractValidator<InAppNotification>
{
    public InAppNotificationValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty()
            .WithMessage("UserId is required");

        RuleFor(x => x.Title)
            .NotEmpty()
            .WithMessage("Title is required")
            .MaximumLength(500)
            .WithMessage("Title must not exceed 500 characters");

        RuleFor(x => x.Message)
            .NotEmpty()
            .WithMessage("Message is required");
    }
}
