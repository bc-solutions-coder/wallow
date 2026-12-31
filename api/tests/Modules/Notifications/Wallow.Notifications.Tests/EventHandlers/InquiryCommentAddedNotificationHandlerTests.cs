using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public sealed class InquiryCommentAddedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly InquiryCommentAddedEvent _comment = new()
    {
        TenantId = Guid.NewGuid(),
        InquiryId = Guid.NewGuid(),
        InquiryCommentId = Guid.NewGuid(),
        AuthorId = Guid.NewGuid().ToString(),
        AuthorName = "Agent <svg>",
        IsInternal = false,
        SubmitterName = "Ada <script>",
        SubmitterEmail = "Guest+Case@example.org",
        InquirySubject = "Question",
        CommentContent = "A <button> & reply"
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QueuesExactlyTheSubmittedAddressAndEscapesTheReply(bool linked)
    {
        InquiryCommentAddedEvent message = _comment with { SubmitterUserId = linked ? Guid.NewGuid() : null };
        InquiryProof proof = new(message);
        _delivery.EnqueueAsync(Arg.Any<ManagedEmail>(), Arg.Any<CancellationToken>()).Returns(new EmailSubmission(SubmissionStatus.Recorded));

        await InquiryCommentAddedNotificationHandler.Handle(message, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).EnqueueAsync(Arg.Is<ManagedEmail>(request =>
            request.SourceId == message.EventId &&
            request.Destinations.Single().Mailbox == message.SubmitterEmail &&
            request.Policy == (linked ? EmailPolicy.Preference : EmailPolicy.Guest) &&
            request.NotificationType == (linked ? "InquiryComment" : null) &&
            request.Html.Contains("&lt;button&gt; &amp; reply") && request.Html.Contains("&lt;svg&gt;") &&
            request.Html.Contains("&lt;script&gt;") && !request.Html.Contains("<script>")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InternalCommentsNeverReachEmailEvenWhenTheEnvelopeSaysPublic()
    {
        InquiryCommentAddedEvent note = _comment with { IsInternal = true };
        InquiryProof proof = new(note);

        await InquiryCommentAddedNotificationHandler.Handle(note, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => InquiryCommentAddedNotificationHandler.Handle(
            _comment, proof.Envelope, proof.Audience, _delivery, TestContext.Current.CancellationToken));
        _delivery.ReceivedCalls().Should().BeEmpty();
    }
}
