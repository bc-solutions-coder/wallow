using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.Setup;

public sealed class UninitializedFactory : WallowApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["AdminBootstrap:Email"] = string.Empty }));
    }
}

[Trait("Category", "Integration")]
public sealed class FirstRunTests(UninitializedFactory factory) : IClassFixture<UninitializedFactory>
{
    [Fact]
    public async Task Only_one_anonymous_request_can_install_and_no_data_access_is_implied()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = factory.CreateClient();
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        UserManager<WallowUser> users = scope.ServiceProvider.GetRequiredService<UserManager<WallowUser>>();
        WallowUser existing = WallowUser.Create("Existing", "Person", "person@example.org", TimeProvider.System);
        (await users.CreateAsync(existing)).Succeeded.Should().BeTrue();
        (await SetupAsync(existing.Email!)).Should().Be(HttpStatusCode.Conflict);
        (await db.Installations.AnyAsync(ct)).Should().BeFalse();
        (await db.PlatformOperators.AnyAsync(ct)).Should().BeFalse();

        HttpStatusCode[] results = await Task.WhenAll(SetupAsync("first@example.org"), SetupAsync("second@example.org"));
        results.Should().BeEquivalentTo([HttpStatusCode.NoContent, HttpStatusCode.Conflict]);
        (await SetupAsync("third@example.org")).Should().Be(HttpStatusCode.Conflict);

        Installation installation = await db.Installations.SingleAsync(ct);
        Tenant tenant = await db.Tenants.SingleAsync(ct);
        tenant.Id.Should().Be(installation.DefaultTenantId);
        (await db.Products.SingleAsync(ct)).TenantId.Should().Be(tenant.Id);
        (await db.PlatformOperators.SingleAsync(ct)).UserId.Should().NotBe(existing.Id);
        (await db.Users.CountAsync(ct)).Should().Be(2);
        (await db.Memberships.AnyAsync(ct)).Should().BeFalse();
        (await db.ProductAdmissions.AnyAsync(ct)).Should().BeFalse();
        (await db.UserClaims.AnyAsync(ct)).Should().BeFalse();

        async Task<HttpStatusCode> SetupAsync(string email)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync("/v1/identity/setup/admin", new
            {
                email, password = "Install123!", firstName = "Platform", lastName = "Operator", organizationName = "Wallow"
            }, ct);
            return response.StatusCode;
        }
    }
}
