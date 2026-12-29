using FluentValidation.TestHelper;
using Wallow.Notifications.Application.Channels.Sms.Delivery;

namespace Wallow.Notifications.Tests.Application.Delivery.Sms;

public class SmsDeliveryValidatorTests
{
    private readonly SmsDeliveryValidator _validator = new();

    [Fact]
    public void Should_Not_Have_Error_When_ValidRequest()
    {
        SmsDelivery request = new("+12025550100", "Hello!");
        TestValidationResult<SmsDelivery> result = _validator.TestValidate(request);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Should_Have_Error_When_ToIsEmpty()
    {
        SmsDelivery request = new(string.Empty, "Hello!");
        TestValidationResult<SmsDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.To);
    }

    [Fact]
    public void Should_Have_Error_When_BodyIsEmpty()
    {
        SmsDelivery request = new("+12025550100", string.Empty);
        TestValidationResult<SmsDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Body);
    }
}
