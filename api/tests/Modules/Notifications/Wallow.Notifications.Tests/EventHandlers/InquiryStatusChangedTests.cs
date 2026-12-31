using System.Text.Json;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Notifications.Tests.EventHandlers;

public sealed class InquiryStatusChangedTests
{
    private readonly IEmailDeliveryService _mail = Substitute.For<IEmailDeliveryService>();
    private readonly ISseDispatcher _sse = Substitute.For<ISseDispatcher>();
    private readonly IInquiryStatusReader _reader = Substitute.For<IInquiryStatusReader>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly Envelope _envelope = new();
    private readonly InquiryStatusAudience _audience;
    private readonly InquiryStatusChangedEvent _change = new()
    {
        TenantId = Guid.NewGuid(),
        InquiryId = Guid.NewGuid(),
        OldStatus = "New",
        NewStatus = "Reviewed",
        ChangedAt = DateTime.UtcNow,
        SubmitterEmail = "Guest+Case@example.org"
    };

    public InquiryStatusChangedTests()
    {
        _tenant.IsResolved.Returns(true);
        _tenant.TenantId.Returns(TenantId.Create(_change.TenantId));
        _envelope.Headers["X-Tenant-Id"] = _change.TenantId.ToString();
        _audience = new InquiryStatusAudience(_tenant, [_reader]);
        _reader.FindAsync(_change.TenantId, _change.EventId, Arg.Any<CancellationToken>())
            .Returns(new InquiryStatusReceipt(_change, null));
        _mail.EnqueueAsync(Arg.Any<ManagedEmail>(), Arg.Any<CancellationToken>()).Returns(new EmailSubmission(SubmissionStatus.Recorded));
    }

    [Fact]
    public async Task SendsOneManagedGuestEmailAndOnlyPublicFieldsToReaders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await InquiryStatusChangedNotificationHandler.Handle(_change, _envelope, _audience, _mail, ct);
        await InquiryStatusChangedSseHandler.Handle(_change, _envelope, _audience, _sse, ct);
        await _mail.Received(1).EnqueueAsync(Arg.Is<ManagedEmail>(m =>
            m.SourceId == _change.EventId && m.Policy == EmailPolicy.Guest &&
            m.Destinations.Single().Mailbox == _change.SubmitterEmail && m.Destinations.Single().UserId == null &&
            m.Subject.Contains(_change.InquiryId.ToString()) && m.Html.Contains("New") && m.Html.Contains("Reviewed")), ct);
        await _sse.Received(1).SendToTenantAsync(_change.TenantId, Arg.Is<RealtimeEnvelope>(e =>
            e.Type == "InquiryStatusUpdated" && e.RequiredPermission == PermissionType.InquiriesRead &&
            JsonSerializer.Serialize(e.Payload, (JsonSerializerOptions?)null) ==
                JsonSerializer.Serialize(new { _change.InquiryId, _change.NewStatus }, (JsonSerializerOptions?)null)), ct);
        await _mail.DidNotReceiveWithAnyArgs().SendAsync(default!, ct);
    }

    [Theory]
    [InlineData("unresolved")]
    [InlineData("missing-header")]
    [InlineData("wrong-header")]
    [InlineData("wrong-scope")]
    [InlineData("empty-tenant")]
    [InlineData("missing-inquiry")]
    [InlineData("unknown-transition")]
    [InlineData("missing-address")]
    [InlineData("different-address")]
    [InlineData("different-user")]
    [InlineData("different-status")]
    public async Task UnverifiedEvent_ReachesNeitherChannel(string problem)
    {
        InquiryStatusChangedEvent message = _change;
        switch (problem)
        {
            case "unresolved": _tenant.IsResolved.Returns(false); break;
            case "missing-header": _envelope.Headers.Clear(); break;
            case "wrong-header": _envelope.Headers["X-Tenant-Id"] = Guid.NewGuid().ToString(); break;
            case "wrong-scope": _tenant.TenantId.Returns(TenantId.New()); break;
            case "empty-tenant": message = message with { TenantId = Guid.Empty }; break;
            case "missing-inquiry": message = message with { InquiryId = Guid.Empty }; break;
            case "unknown-transition": message = message with { EventId = Guid.NewGuid() }; break;
            case "missing-address": message = message with { SubmitterEmail = "" }; break;
            case "different-address": message = message with { SubmitterEmail = "another@example.org" }; break;
            case "different-user": message = message with { SubmitterId = Guid.NewGuid().ToString() }; break;
            case "different-status": message = message with { NewStatus = "Closed" }; break;
            default: throw new ArgumentOutOfRangeException(nameof(problem));
        }

        CancellationToken ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InquiryStatusChangedNotificationHandler.Handle(message, _envelope, _audience, _mail, ct));
        await InquiryStatusChangedSseHandler.Handle(message, _envelope, _audience, _sse, ct);
        _mail.ReceivedCalls().Should().BeEmpty();
        _sse.ReceivedCalls().Should().BeEmpty();
    }
}
