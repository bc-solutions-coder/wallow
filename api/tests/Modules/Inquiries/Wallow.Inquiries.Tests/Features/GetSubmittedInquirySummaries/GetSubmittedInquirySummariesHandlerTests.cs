using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquirySummaries;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Tests.Features.GetSubmittedInquirySummaries;

public sealed class GetSubmittedInquirySummariesHandlerTests
{
    [Fact]
    public async Task OtherSubmittersAndAnonymousRowsCannotCreateAnotherPage()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        Inquiry mine = InquiryTestDatabase.NewInquiry("alice");
        db.AddRange(mine, InquiryTestDatabase.NewInquiry("bob"), InquiryTestDatabase.NewInquiry(null));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        GetSubmittedInquirySummariesHandler handler = new(db);
        InquiryWindow page = await handler.Handle(new(new(null, 1, null), "alice"), ct);
        page.Items.Should().ContainSingle().Which.Id.Should().Be(mine.Id.Value);
        page.HasMore.Should().BeFalse();
        db.ChangeTracker.Entries().Should().BeEmpty();
    }
}
