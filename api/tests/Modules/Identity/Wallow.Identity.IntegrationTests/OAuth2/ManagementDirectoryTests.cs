using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.OAuth2;

public sealed class ManagementDirectoryTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    private const string Tenants = "/v1/identity/management/tenants";
    private const string Secret = "Directory-management-test-secret";
    private const string Password = "DirectoryMember1!";

    [Fact]
    public async Task Management_requires_its_own_audience_and_live_independent_assignments()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IdentityDbContext db = ScopedServices.GetRequiredService<IdentityDbContext>();
        await AuthorizationCodeFlowHarness.RegisterClientAsync(ScopedServices, "management", Secret, null,
            ["openid", "profile"], firstParty: true, ct: ct);
        using HttpClient platform = await ManagementClientAsync("admin@wallow.test", "Admin1234!");
        string suffix = Guid.NewGuid().ToString("N");
        string email = $"directory-{suffix}@example.org";
        Guid actor = await AuthorizationCodeFlowHarness.CreateUserAsync(ScopedServices, email, Password);
        using HttpClient member = await ManagementClientAsync(email, Password);
        DirectoryEntry entry = new("New tenant", $"new-{suffix}");

        using HttpResponseMessage create = await platform.PostAsJsonAsync(Tenants, entry, ct);
        create.EnsureSuccessStatusCode();
        ManagedTenant tenant = (await create.Content.ReadFromJsonAsync<ManagedTenant>(ct))!;
        string products = $"{Tenants}/{tenant.Id}/products";
        (await db.Memberships.AnyAsync(m => m.TenantId == TenantId.Create(tenant.Id), ct)).Should().BeFalse();
        (await platform.PostAsJsonAsync(products, entry, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await member.PostAsJsonAsync(Tenants, entry, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.GetFromJsonAsync<TenantDirectoryView>(Tenants, ct))!.Tenants.Should().BeEmpty();

        Guid admin = await db.Roles.Where(r => r.NormalizedName == "ADMIN" && r.TenantId == Guid.Empty)
            .Select(r => r.Id).SingleAsync(ct);
        Membership assignment = Membership.Enroll(actor, TenantId.Create(tenant.Id), admin, TimeProvider.System);
        db.Memberships.Add(assignment);
        await db.SaveChangesAsync(ct);
        (await member.GetFromJsonAsync<TenantDirectoryView>(Tenants, ct))!.Tenants.Should()
            .ContainSingle(t => t.Id == tenant.Id && t.CanManageProducts && !t.CanEdit);
        using HttpResponseMessage response = await member.PostAsJsonAsync(products, entry, ct);
        response.EnsureSuccessStatusCode();
        ManagedProduct product = (await response.Content.ReadFromJsonAsync<ManagedProduct>(ct))!;
        product.TenantId.Should().Be(tenant.Id);
        product.Id.Should().NotBe(tenant.Id);
        (await member.PatchAsJsonAsync($"{Tenants}/{Guid.NewGuid()}/products/{product.Id}", entry, ct))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await member.PatchAsJsonAsync($"{products}/{product.Id}", new DirectoryEntry("Renamed", "rename"), ct))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        string support = $"{products}/{product.Id}/support";
        using HttpResponseMessage request = await platform.PostAsJsonAsync(support,
            new SupportReason("Troubleshoot delivery", DateTimeOffset.UtcNow.AddHours(1)), ct);
        request.EnsureSuccessStatusCode();
        SupportReview review = (await request.Content.ReadFromJsonAsync<SupportReview>(ct))!;
        string approve = $"{support}/{review.Id}/approve";
        (await platform.PostAsJsonAsync(approve, new { }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using HttpResponseMessage approved = await member.PostAsJsonAsync(approve, new { }, ct);
        approved.EnsureSuccessStatusCode();
        (await approved.Content.ReadFromJsonAsync<SupportReview>(ct))!.ApprovedBy.Should().Be(actor);
        (await db.ProductAdmissions.AnyAsync(a => a.TenantId == TenantId.Create(tenant.Id), ct)).Should().BeFalse();

        db.Memberships.Remove(assignment);
        await db.SaveChangesAsync(ct);
        (await member.GetAsync(products, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task<HttpClient> ManagementClientAsync(string email, string password)
    {
        using AuthorizationCodeFlowHarness harness = new(Factory);
        await harness.SignInAsync(email, password);
        TokenOutcome result = await harness.AcquireTokensAsync("management", Secret, "openid profile");
        string token = result.RequireAccessToken();
        AuthorizationCodeFlowHarness.ReadClaimValues(token, "aud").Should().Equal("wallow-management");
        AuthorizationCodeFlowHarness.ReadClaimValues(token, "org_id").Should().BeEmpty();
        AuthorizationCodeFlowHarness.ReadClaimValues(token, "product_id").Should().BeEmpty();
        HttpClient client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
