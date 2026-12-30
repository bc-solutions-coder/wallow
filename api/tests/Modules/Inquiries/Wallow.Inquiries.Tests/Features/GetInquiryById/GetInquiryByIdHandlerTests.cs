using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Application.Queries.GetInquiryById;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Tests.Features.GetInquiryById;

public sealed class GetInquiryByIdHandlerTests
{
    [Fact]
    public async Task DetailProjectsEveryFieldAndHidesForeignRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        Inquiry row = InquiryTestDatabase.NewInquiry();
        db.Add(row);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        GetInquiryByIdHandler handler = new(db);
        (await handler.Handle(new(row.Id.Value), ct)).Value.Should().Be(row.ToDto());
        (await handler.Handle(new(Guid.NewGuid()), ct)).Error.Code.Should().Be(InquiriesErrors.InquiryNotFound.Code);
        db.ChangeTracker.Entries().Should().BeEmpty();
        db.SetTenant(Shared.Kernel.Identity.TenantId.New());
        (await handler.Handle(new(row.Id.Value), ct)).IsFailure.Should().BeTrue();
    }
}
