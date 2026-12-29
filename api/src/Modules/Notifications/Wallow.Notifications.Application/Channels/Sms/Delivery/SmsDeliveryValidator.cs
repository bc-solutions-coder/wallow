using FluentValidation;

namespace Wallow.Notifications.Application.Channels.Sms.Delivery;

public sealed class SmsDeliveryValidator : AbstractValidator<SmsDelivery>
{
    public SmsDeliveryValidator()
    {
        RuleFor(x => x.To)
            .NotEmpty().WithMessage("Recipient phone number is required");

        RuleFor(x => x.Body)
            .NotEmpty().WithMessage("Message body is required");
    }
}
