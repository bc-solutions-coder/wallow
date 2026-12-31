using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Infrastructure.Services;

public sealed class InquiryStatusReader(IDbContextFactory<InquiriesDbContext> factory, ITenantContext tenant, IConfiguration configuration)
    : IInquiryStatusReader
{
    public async Task<InquirySubmittedEvent?> FindSubmissionAsync(Guid tenantId, Guid eventId, CancellationToken cancellationToken)
    {
        if (!Owns(tenantId, eventId))
        {
            return null;
        }

        await using InquiriesDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        db.SetTenant(tenant.TenantId);
        var row = await (from notice in db.Notices
                         join inquiry in db.Inquiries on notice.InquiryId equals inquiry.Id
                         where notice.Id == eventId && notice.CommentId == null
                         select new { notice, inquiry }).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        InquirySubmittedEvent submission = InquirySubmittedMapper.FromSubmission(
            row.inquiry, configuration, eventId, row.notice.OccurredAt);
        return InquirySubmittedMapper.AudienceHash(submission) == row.notice.AdminAudienceHash ? submission : null;
    }

    public async Task<InquiryCommentReceipt?> FindCommentAsync(Guid tenantId, Guid transitionId, CancellationToken cancellationToken)
    {
        if (!Owns(tenantId, transitionId))
        {
            return null;
        }

        await using InquiriesDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        db.SetTenant(tenant.TenantId);
        var row = await (from notice in db.Notices
                         join inquiry in db.Inquiries on notice.InquiryId equals inquiry.Id
                         join comment in db.InquiryComments on notice.CommentId equals comment.Id
                         where notice.Id == transitionId && comment.InquiryId == inquiry.Id
                         select new { notice, inquiry, comment }).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }
        return new InquiryCommentReceipt(InquiryCommentAddedMapper.FromComment(
            row.comment, row.inquiry, transitionId, row.notice.OccurredAt, row.notice.SubmitterUserId), row.inquiry.SubmitterId);
    }

    private bool Owns(Guid tenantId, Guid eventId) =>
        tenant.IsResolved && tenantId != Guid.Empty && tenant.TenantId.Value == tenantId && eventId != Guid.Empty;

    public async Task<InquiryStatusReceipt?> FindAsync(Guid tenantId, Guid transitionId, CancellationToken cancellationToken)
    {
        if (!Owns(tenantId, transitionId))
        {
            return null;
        }

        // Read from the primary every time, including immediately before transport.
        await using InquiriesDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        db.SetTenant(tenant.TenantId);
        return await (from change in db.StatusTransitions
                      join inquiry in db.Inquiries on change.InquiryId equals inquiry.Id
                      where change.Id == transitionId
                      select new InquiryStatusReceipt(new InquiryStatusChangedEvent
                      {
                          EventId = change.Id,
                          OccurredAt = change.ChangedAt,
                          ChangedAt = change.ChangedAt,
                          TenantId = tenantId,
                          InquiryId = inquiry.Id.Value,
                          OldStatus = change.OldStatus,
                          NewStatus = change.NewStatus,
                          SubmitterId = change.SubmitterId,
                          SubmitterEmail = inquiry.Email
                      }, inquiry.SubmitterId)).SingleOrDefaultAsync(cancellationToken);
    }
}
