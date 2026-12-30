using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Application.Queries.GetInquiryComments;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Tests.Features.GetInquiryComments;

public sealed class GetInquiryCommentsHandlerTests
{
    [Fact]
    public async Task OwnerSeesOnlyPublicCommentsAndStaffSeeAllInOrder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        Inquiry parent = InquiryTestDatabase.NewInquiry();
        db.Add(parent);
        await db.SaveChangesAsync(ct);
        GetInquiryCommentsHandler handler = new(db);
        (await handler.Handle(new(parent.Id, false, "owner"), ct)).Value.Should().BeEmpty();
        (await handler.Handle(new(parent.Id, false, "another"), ct)).IsFailure.Should().BeTrue();
        (await handler.Handle(new(parent.Id, false, null), ct)).IsFailure.Should().BeTrue();
        (await handler.Handle(new(InquiryId.New(), true, null), ct)).Value.Should().BeEmpty();

        InquiryComment note = InquiryComment.Create(parent.TenantId, parent.Id, "author", "Author", "staff", true, TimeProvider.System);
        note.SetCreated(DateTimeOffset.UtcNow.AddDays(-1));
        InquiryComment reply = InquiryComment.Create(parent.TenantId, parent.Id, "author", "Author", "public", false, TimeProvider.System);
        db.AddRange(note, reply);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        (await handler.Handle(new(parent.Id, true, null), ct)).Value.Select(row => row.Content).Should().Equal("staff", "public");
        (await handler.Handle(new(parent.Id, false, "owner"), ct)).Value.Should().ContainSingle()
            .Which.Should().Be(reply.ToCommentDto());
        db.ChangeTracker.Entries().Should().BeEmpty();
        db.SetTenant(Shared.Kernel.Identity.TenantId.New());
        (await handler.Handle(new(parent.Id, false, "owner"), ct)).IsFailure.Should().BeTrue();
    }
}
