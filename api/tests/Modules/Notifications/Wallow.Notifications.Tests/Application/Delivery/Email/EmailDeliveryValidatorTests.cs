using FluentValidation.TestHelper;
using Wallow.Notifications.Application.Channels.Email.Delivery;

namespace Wallow.Notifications.Tests.Application.Delivery.Email;

public class EmailDeliveryValidatorTests
{
    private readonly EmailDeliveryValidator _validator = new();

    [Fact]
    public void Should_Not_Have_Error_When_ValidRequest()
    {
        EmailDelivery request = new("user@test.com", null, "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Should_Have_Error_When_ToIsEmpty()
    {
        EmailDelivery request = new(string.Empty, null, "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.To);
    }

    [Fact]
    public void Should_Have_Error_When_ToIsInvalidEmail()
    {
        EmailDelivery request = new("not-an-email", null, "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.To);
    }

    [Fact]
    public void Should_Have_Error_When_FromIsInvalidEmail()
    {
        EmailDelivery request = new("user@test.com", "bad-email", "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.From);
    }

    [Fact]
    public void Should_Not_Have_Error_When_FromIsNull()
    {
        EmailDelivery request = new("user@test.com", null, "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldNotHaveValidationErrorFor(x => x.From);
    }

    [Fact]
    public void Should_Have_Error_When_SubjectIsEmpty()
    {
        EmailDelivery request = new("user@test.com", null, string.Empty, "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Subject);
    }

    [Fact]
    public void Should_Have_Error_When_BodyIsEmpty()
    {
        EmailDelivery request = new("user@test.com", null, "Subject", string.Empty);
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Body);
    }

    [Theory]
    [InlineData("user@test.com\r")]
    [InlineData("user@test.com\n")]
    [InlineData("user@test.com\r\nBcc: attacker@evil.com")]
    public void Should_Have_Error_When_ToContainsNewlines(string to)
    {
        EmailDelivery request = new(to, null, "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.To)
            .WithErrorMessage("Recipient email must not contain control characters");
    }

    [Theory]
    [InlineData("sender@test.com\r")]
    [InlineData("sender@test.com\n")]
    [InlineData("sender@test.com\r\nBcc: attacker@evil.com")]
    public void Should_Have_Error_When_FromContainsNewlines(string from)
    {
        EmailDelivery request = new("user@test.com", from, "Subject", "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.From)
            .WithErrorMessage("Sender email must not contain control characters");
    }

    [Theory]
    [InlineData("Subject\r")]
    [InlineData("Subject\n")]
    [InlineData("Subject\r\nBcc: attacker@evil.com")]
    public void Should_Have_Error_When_SubjectContainsNewlines(string subject)
    {
        EmailDelivery request = new("user@test.com", null, subject, "Body");
        TestValidationResult<EmailDelivery> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Subject)
            .WithErrorMessage("Subject must not contain control characters");
    }
}
