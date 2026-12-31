using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Interfaces;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Tests.Application.Commands.UpdateInquiryStatus;

public class UpdateInquiryStatusHandlerTests
{
    private readonly IInquiryStatusOutbox _outbox = Substitute.For<IInquiryStatusOutbox>();

    public UpdateInquiryStatusHandlerTests()
    {
        _outbox.TryCommitAsync(Arg.Any<InquiryStatusChangedEvent>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private static Inquiry CreateNewInquiry()
    {
        Inquiry inquiry = Inquiry.Create("Test", "test@example.com", "555-0100", null, null, "Type", "Budget", "Timeline", "Message", "1.1.1.1", TimeProvider.System);
        inquiry.ClearDomainEvents();
        return inquiry;
    }

    [Fact]
    public async Task HandleAsync_WhenInquiryExists_TransitionsAndReturnsDto()
    {
        IInquiryRepository repo = Substitute.For<IInquiryRepository>();
        Inquiry inquiry = CreateNewInquiry();
        repo.GetByIdAsync(Arg.Any<InquiryId>(), Arg.Any<CancellationToken>()).Returns(inquiry);

        UpdateInquiryStatusCommand command = new(inquiry.Id.Value, InquiryStatus.Reviewed);

        Result<InquiryDto> result = await UpdateInquiryStatusHandler.HandleAsync(command, repo, _outbox, TimeProvider.System, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Status.Should().Be("Reviewed");
    }

    [Fact]
    public async Task HandleAsync_WhenInquiryNotFound_ReturnsNotFoundError()
    {
        IInquiryRepository repo = Substitute.For<IInquiryRepository>();
        repo.GetByIdAsync(Arg.Any<InquiryId>(), Arg.Any<CancellationToken>()).Returns((Inquiry?)null);

        UpdateInquiryStatusCommand command = new(Guid.NewGuid(), InquiryStatus.Reviewed);

        Result<InquiryDto> result = await UpdateInquiryStatusHandler.HandleAsync(command, repo, _outbox, TimeProvider.System, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().EndWith(".NotFound");
    }

    [Fact]
    public async Task HandleAsync_CommitsTheOriginalTransitionAndSubmittedAddress()
    {
        IInquiryRepository repo = Substitute.For<IInquiryRepository>();
        Inquiry inquiry = CreateNewInquiry();
        repo.GetByIdAsync(Arg.Any<InquiryId>(), Arg.Any<CancellationToken>()).Returns(inquiry);

        UpdateInquiryStatusCommand command = new(inquiry.Id.Value, InquiryStatus.Reviewed);

        await UpdateInquiryStatusHandler.HandleAsync(command, repo, _outbox, TimeProvider.System, CancellationToken.None);

        await _outbox.Received(1).TryCommitAsync(Arg.Is<InquiryStatusChangedEvent>(e =>
            e.InquiryId == inquiry.Id.Value && e.EventId == inquiry.DomainEvents.Single().EventId &&
            e.OccurredAt == inquiry.UpdatedAt && e.ChangedAt == e.OccurredAt &&
            e.OldStatus == "New" && e.NewStatus == "Reviewed" && e.SubmitterEmail == inquiry.Email),
            Arg.Any<CancellationToken>());
        await repo.DidNotReceiveWithAnyArgs().SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task HandleAsync_ReportsConflictWhenAnotherWriterWins()
    {
        IInquiryRepository repo = Substitute.For<IInquiryRepository>();
        Inquiry inquiry = CreateNewInquiry();
        repo.GetByIdAsync(inquiry.Id, Arg.Any<CancellationToken>()).Returns(inquiry);
        _outbox.TryCommitAsync(Arg.Any<InquiryStatusChangedEvent>(), Arg.Any<CancellationToken>()).Returns(false);

        Result<InquiryDto> result = await UpdateInquiryStatusHandler.HandleAsync(
            new(inquiry.Id.Value, InquiryStatus.Reviewed), repo, _outbox, TimeProvider.System, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("Inquiries.StatusConflict");
    }
}
