using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquiryCommentAddedSseHandlerTests
{
    private readonly ISseDispatcher _dispatcher = Substitute.For<ISseDispatcher>();
    private readonly ITenantContext _tenantContext = Substitute.For<ITenantContext>();

    private static readonly Guid _tenantId = Guid.NewGuid();
    private const string StaffUserId = "staff-user-1";
    private static readonly Guid _submitterUserId = Guid.NewGuid();

    private Task HandleAsync(InquiryCommentAddedEvent message)
    {
        InquiryProof proof = new(message, _tenantContext);
        return InquiryCommentAddedSseHandler.Handle(message, proof.Envelope, proof.Audience, _dispatcher, TestContext.Current.CancellationToken);
    }

    private static InquiryCommentAddedEvent BuildEvent(
        bool isInternal = false,
        string? authorId = null,
        Guid? submitterUserId = null)
    {
        return new InquiryCommentAddedEvent
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = _tenantId,
            AuthorId = authorId ?? StaffUserId,
            AuthorName = "Staff User",
            IsInternal = isInternal,
            SubmitterEmail = "submitter@test.com",
            SubmitterName = "Test Submitter",
            SubmitterUserId = submitterUserId ?? _submitterUserId,
            InquirySubject = "Test Inquiry",
            CommentContent = "Test comment",
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TenantMismatchDoesNotDispatch(bool isInternal)
    {
        _tenantContext.IsResolved.Returns(true);
        _tenantContext.TenantId.Returns(TenantId.New());

        await HandleAsync(BuildEvent(isInternal));

        _dispatcher.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_InternalComment_SendsToStaffWithPermission()
    {
        _tenantContext.IsResolved.Returns(true);
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantId));

        InquiryCommentAddedEvent @event = BuildEvent(isInternal: true);

        await HandleAsync(@event);

        await _dispatcher.Received(1).SendToTenantPermissionAsync(
            _tenantId,
            PermissionType.InquiriesRead,
            Arg.Is<RealtimeEnvelope>(e =>
                e.Module == "Inquiries" &&
                e.Type == "InquiryCommentAdded"),
            Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToUserAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Handle_StaffComment_SendsToSubmitter()
    {
        _tenantContext.IsResolved.Returns(true);
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantId));

        InquiryCommentAddedEvent @event = BuildEvent(
            authorId: StaffUserId,
            submitterUserId: _submitterUserId);

        await HandleAsync(@event);

        await _dispatcher.Received(1).SendToTenantAsync(
            _tenantId,
            Arg.Is<RealtimeEnvelope>(e =>
                e.Module == "Inquiries" &&
                e.Type == "InquiryCommentAdded" &&
                e.TargetUserId == _submitterUserId.ToString() &&
                ReferenceEquals(e.Payload, @event)),
            Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToUserAsync(default!, default!, TestContext.Current.CancellationToken);
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToTenantPermissionAsync(default, default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Handle_SubmitterComment_SendsToStaffWithPermission()
    {
        _tenantContext.IsResolved.Returns(true);
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantId));

        InquiryCommentAddedEvent @event = BuildEvent(
            authorId: _submitterUserId.ToString("N").ToUpperInvariant(),
            submitterUserId: _submitterUserId);

        await HandleAsync(@event);

        await _dispatcher.Received(1).SendToTenantPermissionAsync(
            _tenantId,
            PermissionType.InquiriesRead,
            Arg.Is<RealtimeEnvelope>(e =>
                e.Module == "Inquiries" &&
                e.Type == "InquiryCommentAdded"),
            Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToUserAsync(default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Handle_StaffComment_NoSubmitterUserId_DoesNotDispatch()
    {
        _tenantContext.IsResolved.Returns(true);
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantId));

        InquiryCommentAddedEvent @event = BuildEvent(authorId: StaffUserId) with
        {
            SubmitterUserId = null,
        };

        await HandleAsync(@event);

        await _dispatcher.DidNotReceiveWithAnyArgs().SendToUserAsync(default!, default!, TestContext.Current.CancellationToken);
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToTenantAsync(default, default!, TestContext.Current.CancellationToken);
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToTenantPermissionAsync(default, default!, default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Handle_TenantUnresolved_DoesNotDispatch()
    {
        _tenantContext.IsResolved.Returns(false);

        await HandleAsync(BuildEvent());

        await _dispatcher.DidNotReceiveWithAnyArgs().SendToTenantAsync(default, default!, TestContext.Current.CancellationToken);
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToTenantPermissionAsync(default, default!, default!, TestContext.Current.CancellationToken);
        await _dispatcher.DidNotReceiveWithAnyArgs().SendToUserAsync(default!, default!, TestContext.Current.CancellationToken);
    }
}
