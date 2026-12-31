using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Factories;

namespace Wallow.Api.Tests.Integration.Inquiries;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
[Trait("Category", "CrossTenant")]
public sealed class InquiryApiKeyTests(WallowApiFactory factory)
{
    private const string Keys = "/v1/identity/auth/keys";
    private const string Inquiries = "/v1/inquiries";

    [Fact]
    public async Task ScopedKeyReadsOnlyTheIssuingTenantUntilRevocation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid user = Guid.NewGuid();
        Guid tenant = Guid.NewGuid();
        Guid otherTenant = Guid.NewGuid();
        using HttpClient owner = Admin(user, tenant);
        using HttpClient other = Admin(user, otherTenant);
        Guid ownId = await SubmitAsync(owner, ct);
        Guid otherId = await SubmitAsync(other, ct);
        ApiKeyCreatedResponse key = await IssueAsync(owner, "inquiries.read", ct);

        // A Wolverine handler scope must fall back to the authenticated ambient tenant.
        // A synthetic test tenant would mask the key's organization in that scope.
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>())));
        using HttpClient consumer = host.CreateClient();
        consumer.DefaultRequestHeaders.Add("X-Api-Key", key.ApiKey);
        consumer.DefaultRequestHeaders.Add("X-Tenant-Id", otherTenant.ToString());
        InquiryResponse[]? rows = await consumer.GetFromJsonAsync<InquiryResponse[]>(Inquiries, ct);
        rows.Should().NotBeNull();
        rows.Should().ContainSingle(row => row.Id == ownId);
        rows.Should().NotContain(row => row.Id == otherId);

        using HttpResponseMessage revoked = await owner.DeleteAsync($"{Keys}/{key.KeyId}", ct);
        revoked.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using HttpResponseMessage denied = await consumer.GetAsync(Inquiries, ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnUnrelatedScopeCannotReadInquiries()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient owner = Admin(Guid.NewGuid(), Guid.NewGuid());
        ApiKeyCreatedResponse key = await IssueAsync(owner, "storage.read", ct);
        using HttpClient consumer = factory.CreateClient();
        consumer.DefaultRequestHeaders.Add("X-Api-Key", key.ApiKey);
        using HttpResponseMessage response = await consumer.GetAsync(Inquiries, ct);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient Admin(Guid user, Guid tenant)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", user.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenant.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        return client;
    }

    private static async Task<ApiKeyCreatedResponse> IssueAsync(HttpClient owner, string scope, CancellationToken ct)
    {
        using HttpResponseMessage response = await owner.PostAsJsonAsync(Keys,
            new { name = "Inquiries client", scopes = new[] { scope } }, ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<ApiKeyCreatedResponse>(ct))!;
    }

    private static async Task<Guid> SubmitAsync(HttpClient client, CancellationToken ct)
    {
        SubmitInquiryRequest body = new("Test", "test@example.com", "555-0100", null, "Web", "Flexible", "April", "Test request");
        using HttpResponseMessage response = await client.PostAsJsonAsync(Inquiries, body, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<InquiryResponse>(ct))!.Id;
    }
}
