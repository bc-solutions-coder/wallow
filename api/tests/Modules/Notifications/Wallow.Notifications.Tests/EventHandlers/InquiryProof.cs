using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Notifications.Tests.EventHandlers;

internal sealed class InquiryProof
{
    private readonly IInquiryStatusReader _reader = Substitute.For<IInquiryStatusReader>();
    public Envelope Envelope { get; } = new();
    public InquiryStatusAudience Audience { get; }

    public InquiryProof(InquirySubmittedEvent message, ITenantContext? tenant = null) : this(message.TenantId, tenant)
    {
        _reader.FindSubmissionAsync(message.TenantId, message.EventId, Arg.Any<CancellationToken>())
            .Returns(message with { AdminUserIds = message.AdminUserIds.ToArray() });
    }

    public InquiryProof(InquiryCommentAddedEvent message, ITenantContext? tenant = null) : this(message.TenantId, tenant)
    {
        _reader.FindCommentAsync(message.TenantId, message.EventId, Arg.Any<CancellationToken>())
            .Returns(new InquiryCommentReceipt(message, message.SubmitterUserId?.ToString()));
    }

    private InquiryProof(Guid tenantId, ITenantContext? tenant)
    {
        if (tenant is null)
        {
            tenant = Substitute.For<ITenantContext>();
            tenant.IsResolved.Returns(true);
            tenant.TenantId.Returns(TenantId.Create(tenantId));
        }
        Envelope.Headers["X-Tenant-Id"] = tenantId.ToString();
        Audience = new InquiryStatusAudience(tenant, [_reader]);
    }
}
