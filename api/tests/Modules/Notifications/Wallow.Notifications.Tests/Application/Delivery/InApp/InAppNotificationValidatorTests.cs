using FluentValidation.TestHelper;
using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Domain.Enums;

namespace Wallow.Notifications.Tests.Application.Delivery.InApp;

public class InAppNotificationValidatorTests
{
    private readonly InAppNotificationValidator _validator = new();

    [Fact]
    public void Should_Not_Have_Error_When_ValidRequest()
    {
        InAppNotification request = new(Guid.NewGuid(), NotificationType.TaskAssigned, "Title", "Message");
        TestValidationResult<InAppNotification> result = _validator.TestValidate(request);
        result.ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Should_Have_Error_When_UserIdIsEmpty()
    {
        InAppNotification request = new(Guid.Empty, NotificationType.TaskAssigned, "Title", "Message");
        TestValidationResult<InAppNotification> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.UserId);
    }

    [Fact]
    public void Should_Have_Error_When_TitleIsEmpty()
    {
        InAppNotification request = new(Guid.NewGuid(), NotificationType.SystemAlert, string.Empty, "Message");
        TestValidationResult<InAppNotification> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Title);
    }

    [Fact]
    public void Should_Have_Error_When_MessageIsEmpty()
    {
        InAppNotification request = new(Guid.NewGuid(), NotificationType.Mention, "Title", string.Empty);
        TestValidationResult<InAppNotification> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Message);
    }

    [Fact]
    public void Should_Have_Error_When_TitleExceedsMaxLength()
    {
        InAppNotification request = new(Guid.NewGuid(), NotificationType.TaskAssigned, new string('a', 501), "Message");
        TestValidationResult<InAppNotification> result = _validator.TestValidate(request);
        result.ShouldHaveValidationErrorFor(x => x.Title);
    }
}
