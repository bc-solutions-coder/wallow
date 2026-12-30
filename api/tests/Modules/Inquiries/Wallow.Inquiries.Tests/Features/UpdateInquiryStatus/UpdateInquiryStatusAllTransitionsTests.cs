using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Exceptions;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Tests.Features.UpdateInquiryStatus;

public sealed class UpdateInquiryStatusAllTransitionsTests
{
    public static TheoryData<InquiryStatus, InquiryStatus> Pairs
    {
        get
        {
            TheoryData<InquiryStatus, InquiryStatus> data = new();
            foreach (InquiryStatus from in Enum.GetValues<InquiryStatus>())
            {
                foreach (InquiryStatus to in Enum.GetValues<InquiryStatus>())
                {
                    data.Add(from, to);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void OnlyTheNextTransitionRaisesAnIntegrationFact(InquiryStatus from, InquiryStatus to)
    {
        Inquiry inquiry = InquiryTestDatabase.NewInquiry();
        while (inquiry.Status < from)
        {
            inquiry.TransitionTo(inquiry.Status + 1, TimeProvider.System);
        }

        inquiry.ClearDomainEvents();
        if (to != from + 1)
        {
            Action change = () => inquiry.TransitionTo(to, TimeProvider.System);
            change.Should().Throw<InvalidInquiryStatusTransitionException>();
            inquiry.Status.Should().Be(from);
            inquiry.DomainEvents.Should().BeEmpty();
            return;
        }

        inquiry.TransitionTo(to, TimeProvider.System);
        InquiryStatusChangedEvent message = InquiryStatusChangedMapper.Map(inquiry);
        message.EventId.Should().Be(inquiry.DomainEvents.Single().EventId);
        message.ChangedAt.Should().Be(inquiry.UpdatedAt!.Value);
        message.OldStatus.Should().Be(from.ToString());
        message.NewStatus.Should().Be(to.ToString());
        message.SubmitterEmail.Should().Be(inquiry.Email);
    }
}
