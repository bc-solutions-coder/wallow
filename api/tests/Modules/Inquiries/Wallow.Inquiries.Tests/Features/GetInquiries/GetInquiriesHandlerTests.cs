using Wallow.Inquiries.Application.Queries.GetInquiries;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Tests.Features.GetInquiries;

public sealed class GetInquiriesHandlerTests
{
    [Fact]
    public async Task ListFiltersAndSortsWithoutTrackingOrCrossingTenants()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        GetInquiriesHandler handler = new(db);
        (await handler.Handle(new(null), ct)).Value.Should().BeEmpty();

        Inquiry first = InquiryTestDatabase.NewInquiry();
        first.SetCreated(DateTimeOffset.UtcNow.AddDays(-1));
        first.TransitionTo(InquiryStatus.Reviewed, TimeProvider.System);
        Inquiry second = InquiryTestDatabase.NewInquiry();
        db.AddRange(first, second);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        (await handler.Handle(new(null), ct)).Value.Select(row => row.Id).Should().Equal(second.Id.Value, first.Id.Value);
        (await handler.Handle(new(InquiryStatus.Reviewed), ct)).Value.Should().ContainSingle(row => row.Id == first.Id.Value);
        (await handler.Handle(new(InquiryStatus.Closed), ct)).Value.Should().BeEmpty();
        db.ChangeTracker.Entries().Should().BeEmpty();
        db.SetTenant(Shared.Kernel.Identity.TenantId.New());
        (await handler.Handle(new(null), ct)).Value.Should().BeEmpty();
    }
}
