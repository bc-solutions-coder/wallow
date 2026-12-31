using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailTests
{
    private InquirySubmittedEvent Submission(string admin = "Admin+Case@example.org")
    {
        _route.Policy = EmailPolicy.Required;
        _route.Purpose = InquirySubmittedEmail.Purpose;
        _route.SenderProfile = InquirySubmittedEmail.SenderProfile;
        InquirySubmittedEvent message = new()
        {
            TenantId = _route.TenantId,
            InquiryId = Guid.NewGuid(),
            OccurredAt = _clock.Now.UtcDateTime,
            SubmittedAt = _clock.Now.UtcDateTime,
            Name = "Guest",
            Email = "guest@example.org",
            Phone = "555-0100",
            ProjectType = "Demo",
            Message = "Question",
            AdminEmail = admin
        };
        _reader.FindSubmissionAsync(message.TenantId, message.EventId, Arg.Any<CancellationToken>()).Returns(message);
        return message;
    }

    [Fact]
    public async Task SubmittedInquiry_RequiresOriginalRecipientsAndContentBeforeReservingOperation()
    {
        ManagedEmail request = InquirySubmittedEmail.Create(Submission());
        foreach (ManagedEmail forged in new[]
        {
            request with { Destinations = [] },
            request with { Destinations = [new("redirect@example.org")] },
            request with { Destinations = [.. request.Destinations, new("other@example.org")] },
            request with { InquirySubmitted = null },
            request with { Policy = EmailPolicy.Guest },
            request with { Html = "unverified" }
        })
        {
            (await SubmitAsync(forged)).Status.Should().Be(SubmissionStatus.Invalid);
        }
        (await SubmitAsync(request)).Destinations.Should().Equal(EmailStatus.Pending);
        (await RunAsync()).Status.Should().Be(EmailStatus.Accepted);
        _transport.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task SubmittedInquiry_RecordsAnEmptyAudienceAndNeverExpandsItOnReplay()
    {
        InquirySubmittedEvent message = Submission("");
        EmailSubmission original = await SubmitAsync(InquirySubmittedEmail.Create(message));
        original.Status.Should().Be(SubmissionStatus.Recorded);
        original.Destinations.Should().BeEmpty();
        ManagedEmail replay = InquirySubmittedEmail.Create(message with { AdminEmail = "new@example.org" });
        (await SubmitAsync(replay)).Status.Should().Be(SubmissionStatus.Duplicate);
        _transport.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubmittedInquiry_AdminDriftVetoesDeliveryEvenAfterTheAttemptCommits(bool afterAttempt)
    {
        InquirySubmittedEvent message = Submission();
        (await SubmitAsync(InquirySubmittedEmail.Create(message))).Destinations.Should().Equal(EmailStatus.Pending);
        void ChangeAdmin() => _reader.FindSubmissionAsync(message.TenantId, message.EventId, Arg.Any<CancellationToken>())
            .Returns((InquirySubmittedEvent?)null);

        if (afterAttempt)
        {
            _commit.AfterAttempt = ChangeAdmin;
        }
        else
        {
            ChangeAdmin();
        }

        (await RunAsync()).Status.Should().Be(EmailStatus.Suppressed);
        _transport.Sent.Should().BeEmpty();
    }
}
