using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Tests;

internal static class InquiryTestDatabase
{
    public static InquiriesDbContext Open()
    {
        TenantContext tenant = new();
        tenant.SetTenant(TenantId.New(), "Test");
        DbContextOptions<InquiriesDbContext> options = new DbContextOptionsBuilder<InquiriesDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new TenantSaveChangesInterceptor(tenant))
            .Options;
        InquiriesDbContext db = new(options);
        db.SetTenant(tenant.TenantId);
        return db;
    }

    public static Inquiry NewInquiry(string? owner = "owner", string email = "test@example.com") =>
        Inquiry.Create("Test", email, "555-0100", "Acme", owner, "Web", "Flexible", "April", "Details", "10.0.0.1", TimeProvider.System);
}
