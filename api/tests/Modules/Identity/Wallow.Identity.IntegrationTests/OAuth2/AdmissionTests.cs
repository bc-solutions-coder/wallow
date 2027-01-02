using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.OAuth2;

public sealed class AdmissionTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task Signup_is_explicit_and_product_admin_delegation_does_not_extend_to_siblings_or_admin_roles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityDbContext db = ScopedServices.GetRequiredService<IdentityDbContext>();
        IAdmissionDirectory directory = ScopedServices.GetRequiredService<IAdmissionDirectory>();
        TimeProvider time = TimeProvider.System;
        Guid administrator = await PersonAsync();
        Guid customer = await PersonAsync();
        Guid delegateId = await PersonAsync();
        TenantId tenant = AddTestTenant();
        Product target = Product.Create(tenant, "Orders", "orders");
        Product sibling = Product.Create(tenant, "Shipping", "shipping");
        Guid admin = await db.Roles.Where(r => r.TenantId == Guid.Empty && r.NormalizedName == "ADMIN")
            .Select(r => r.Id).SingleAsync(ct);
        db.AddRange(target, sibling, Membership.Enroll(administrator, tenant, admin, time),
            Membership.JoinAsCustomer(delegateId, tenant, time));
        await db.SaveChangesAsync(ct);

        Func<Task> join = () => directory.JoinAsync(customer, tenant.Value, target.Id.Value, ct);
        await join.Should().ThrowAsync<ForbiddenAccessException>();
        await directory.SetEnrollmentAsync(administrator, tenant.Value, target.Id.Value, new EnrollmentMode("members"), ct);
        await join.Should().ThrowAsync<ForbiddenAccessException>();
        await directory.SetEnrollmentAsync(administrator, tenant.Value, target.Id.Value, new EnrollmentMode("public"), ct);
        (await directory.JoinAsync(customer, tenant.Value, target.Id.Value, ct)).Pending.Should().BeFalse();
        (await db.Memberships.SingleAsync(m => m.UserId == customer && m.TenantId == tenant, ct)).RoleIds.Should().BeEmpty();
        (await db.ProductAdmissions.Where(a => a.UserId == customer).ToListAsync(ct)).Should()
            .ContainSingle(a => a.ProductId == target.Id && a.Role == "customer");

        await directory.GrantAsync(administrator, tenant.Value, target.Id.Value, delegateId, "product_admin", ct);
        Func<Task> escalate = () => directory.GrantAsync(delegateId, tenant.Value, target.Id.Value, customer, "product_admin", ct);
        await escalate.Should().ThrowAsync<ForbiddenAccessException>();
        Func<Task> cross = () => directory.GrantAsync(delegateId, tenant.Value, sibling.Id.Value, customer, "customer", ct);
        await cross.Should().ThrowAsync<ForbiddenAccessException>();
        Func<Task> self = () => directory.GrantAsync(delegateId, tenant.Value, target.Id.Value, delegateId, "customer", ct);
        await self.Should().ThrowAsync<ForbiddenAccessException>();

        await directory.SetEnrollmentAsync(administrator, tenant.Value, sibling.Id.Value, new EnrollmentMode("approval"), ct);
        (await directory.JoinAsync(customer, tenant.Value, sibling.Id.Value, ct)).Pending.Should().BeTrue();
        await directory.ReviewAsync(administrator, tenant.Value, sibling.Id.Value, customer, new JoinDecision(true), ct);
        await directory.RevokeAsync(delegateId, tenant.Value, target.Id.Value, customer, "customer", ct);
        (await db.ProductAdmissions.Where(a => a.UserId == customer).ToListAsync(ct)).Should()
            .ContainSingle(a => a.ProductId == sibling.Id && a.Role == "customer");

        await directory.RemoveMemberAsync(administrator, tenant.Value, customer, ct);
        (await db.ProductAdmissions.AnyAsync(a => a.UserId == customer, ct)).Should().BeFalse();
        (await db.Users.AnyAsync(u => u.Id == customer && u.IsActive, ct)).Should().BeTrue();

        Task<Guid> PersonAsync() => AuthorizationCodeFlowHarness.CreateUserAsync(
            ScopedServices, $"admission-{Guid.NewGuid():N}@example.org", "Admission123!");
    }
}
