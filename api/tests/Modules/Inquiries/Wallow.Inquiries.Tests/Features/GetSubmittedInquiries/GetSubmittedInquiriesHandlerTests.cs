using Wallow.Inquiries.Application.Queries.GetSubmittedInquiries;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Tests.Features.GetSubmittedInquiries;

public sealed class GetSubmittedInquiriesHandlerTests
{
    [Fact]
    public async Task OnlyTheNamedSubmittersRowsAreReturnedNewestFirst()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        Inquiry first = InquiryTestDatabase.NewInquiry();
        first.SetCreated(DateTimeOffset.UtcNow.AddDays(-1));
        Inquiry second = InquiryTestDatabase.NewInquiry();
        db.AddRange(first, second, InquiryTestDatabase.NewInquiry(null), InquiryTestDatabase.NewInquiry("other"));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        GetSubmittedInquiriesHandler handler = new(db);
        (await handler.Handle(new("owner"), ct)).Value.Select(row => row.Id).Should().Equal(second.Id.Value, first.Id.Value);
        (await handler.Handle(new("unknown"), ct)).Value.Should().BeEmpty();
        db.ChangeTracker.Entries().Should().BeEmpty();
    }
}
