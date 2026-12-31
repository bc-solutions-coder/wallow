using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public sealed class InquirySubmittedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly InquirySubmittedEvent _submission = new()
    {
        TenantId = Guid.NewGuid(),
        InquiryId = Guid.NewGuid(),
        Name = "Jane <svg>",
        Email = "guest@example.org",
        Phone = "555-0100",
        ProjectType = "Demo\r\nBcc: other@example.org",
        Message = "Please <script>alert()</script>",
        SubmittedAt = DateTime.UtcNow,
        AdminEmail = "Admin+Case@example.org",
        AdminUserIds = [Guid.NewGuid()]
    };

    [Fact]
    public async Task QueuesOnlyTheConfiguredAdminAndEncodesUntrustedFields()
    {
        InquiryProof proof = new(_submission);
        _delivery.EnqueueAsync(Arg.Any<ManagedEmail>(), Arg.Any<CancellationToken>()).Returns(new EmailSubmission(SubmissionStatus.Recorded));
        await InquirySubmittedNotificationHandler.Handle(_submission, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken);
        await _delivery.Received(1).EnqueueAsync(Arg.Is<ManagedEmail>(request =>
            request.SourceId == _submission.EventId && request.Policy == EmailPolicy.Required &&
            request.Destinations.Single().Mailbox == _submission.AdminEmail &&
            request.Subject == "New Inquiry" && request.Html.Contains("&lt;svg&gt;") &&
            request.Html.Contains("&lt;script&gt;") && !request.Html.Contains("<script>")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CannotChangeConfiguredAudienceOrTenantHeader()
    {
        InquiryProof proof = new(_submission);
        await RejectAsync(_submission with { AdminEmail = "redirect@example.org" });
        await RejectAsync(_submission with { AdminUserIds = [Guid.NewGuid()] });
        proof.Envelope.Headers.Clear();
        await RejectAsync(_submission);
        _delivery.ReceivedCalls().Should().BeEmpty();

        async Task RejectAsync(InquirySubmittedEvent message) =>
            await Assert.ThrowsAsync<InvalidOperationException>(() => InquirySubmittedNotificationHandler.Handle(
                message, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken));
    }
}
