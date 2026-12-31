using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetInquirySummaries;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Inquiries.Tests.Features.GetInquirySummaries;

public sealed class GetInquirySummariesHandlerTests
{
    [Fact]
    public async Task TenantAndStatusAreAppliedBeforeTheLookahead()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        Inquiry newest = InquiryTestDatabase.NewInquiry();
        Inquiry older = InquiryTestDatabase.NewInquiry();
        older.SetCreated(DateTimeOffset.UtcNow.AddDays(-1));
        older.TransitionTo(InquiryStatus.Reviewed, TimeProvider.System);
        db.AddRange(newest, older);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        GetInquirySummariesHandler handler = new(db);
        InquiryWindow first = await handler.Handle(new(new(null, 1, null)), ct);
        first.Items.Should().ContainSingle().Which.Id.Should().Be(newest.Id.Value);
        first.HasMore.Should().BeTrue();
        InquiryWindow filtered = await handler.Handle(new(new(InquiryStatus.Reviewed, 1, null)), ct);
        filtered.Items.Should().ContainSingle().Which.Id.Should().Be(older.Id.Value);
        filtered.HasMore.Should().BeFalse();
        db.ChangeTracker.Entries().Should().BeEmpty();

        db.SetTenant(TenantId.New());
        (await handler.Handle(new(new(null, 1, null)), ct)).Items.Should().BeEmpty();
    }
}
