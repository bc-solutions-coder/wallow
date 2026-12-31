using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquirySubmittedInAppHandlerTests
{
    private readonly IInAppNotificationService _delivery = Substitute.For<IInAppNotificationService>();

    [Fact]
    public async Task Handle_FansOutInAppNotificationToAllAdminUserIds()
    {
        Guid adminId1 = Guid.NewGuid();
        Guid adminId2 = Guid.NewGuid();

        InquirySubmittedEvent @event = new()
        {
            TenantId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            Name = "Jane Doe",
            Email = "jane@test.com",
            Phone = "555-0100",
            ProjectType = "Sales Question",
            Message = "I have a question about pricing.",
            SubmittedAt = DateTime.UtcNow,
            AdminEmail = "admin@company.com",
            AdminUserIds = [adminId1, adminId2]
        };

        InquiryProof proof = new(@event);
        await InquirySubmittedInAppHandler.Handle(@event, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(2).SendAsync(
            Arg.Is<InAppNotification>(request =>
                request.Type == NotificationType.InquirySubmitted),
            Arg.Any<CancellationToken>());

        await _delivery.Received(1).SendAsync(
            Arg.Is<InAppNotification>(request => request.UserId == adminId1),
            Arg.Any<CancellationToken>());

        await _delivery.Received(1).SendAsync(
            Arg.Is<InAppNotification>(request => request.UserId == adminId2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_DoesNothing_WhenAdminUserIdsIsEmpty()
    {
        InquirySubmittedEvent @event = new()
        {
            TenantId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            Name = "Jane Doe",
            Email = "jane@test.com",
            Phone = "555-0100",
            ProjectType = "Sales Question",
            Message = "I have a question about pricing.",
            SubmittedAt = DateTime.UtcNow,
            AdminEmail = "admin@company.com",
            AdminUserIds = []
        };

        InquiryProof proof = new(@event);
        await InquirySubmittedInAppHandler.Handle(@event, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken);

        await InquirySubmittedInAppHandler.Handle(@event with { AdminUserIds = null! }, proof.Envelope,
            proof.Audience, _delivery, TestContext.Current.CancellationToken);

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<InAppNotification>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SendsCorrectTitleAndMessage()
    {
        Guid adminId = Guid.NewGuid();

        InquirySubmittedEvent @event = new()
        {
            TenantId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            Name = "John Smith",
            Email = "john@example.com",
            Phone = "555-0200",
            ProjectType = "Website Redesign",
            Message = "Looking for a quote.",
            SubmittedAt = DateTime.UtcNow,
            AdminEmail = "admin@company.com",
            AdminUserIds = [adminId]
        };

        InquiryProof proof = new(@event);
        await InquirySubmittedInAppHandler.Handle(@event, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<InAppNotification>(request =>
                request.Title.Contains("Website Redesign") &&
                request.Message.Contains("John Smith") &&
                request.Message.Contains("john@example.com")),
            Arg.Any<CancellationToken>());
    }
}
