using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Infrastructure.Services;

public sealed class InquiryStatusReader(IDbContextFactory<InquiriesDbContext> factory, ITenantContext tenant)
    : IInquiryStatusReader
{
    public async Task<InquiryStatusReceipt?> FindAsync(Guid tenantId, Guid transitionId, CancellationToken cancellationToken)
    {
        if (!tenant.IsResolved || tenantId == Guid.Empty || tenant.TenantId.Value != tenantId || transitionId == Guid.Empty)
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
