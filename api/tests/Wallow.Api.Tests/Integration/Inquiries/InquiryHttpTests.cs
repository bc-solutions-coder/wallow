using System.Net;
using System.Text.Json;
using Wallow.Inquiries.Api.Contracts;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Tests.Common.Factories;

namespace Wallow.Api.Tests.Integration.Inquiries;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class InquiryHttpTests(WallowApiFactory factory)
{
    private const string Root = "/v1/inquiries";

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/submitted")]
    [InlineData("GET", "/{id}")]
    [InlineData("GET", "/{id}/comments")]
    [InlineData("POST", "")]
    [InlineData("PATCH", "/{id}/status")]
    [InlineData("POST", "/{id}/comments")]
    public async Task AnonymousRequestsAreChallenged(string method, string path)
    {
        using HttpClient client = factory.CreateClient();
        using HttpRequestMessage request = new(new HttpMethod(method), Root + path.Replace("{id}", Guid.NewGuid().ToString(), StringComparison.Ordinal));
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SubmitterAndReaderSeeOnlyTheirPermittedRowsAndComments()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenant = Guid.NewGuid();
        Guid ownerId = Guid.NewGuid();
        using HttpClient owner = Client(tenant, ownerId, "user");
        using HttpClient staff = Client(tenant, Guid.NewGuid(), "admin");
        using HttpClient other = Client(tenant, Guid.NewGuid(), "user");
        using HttpClient foreign = Client(Guid.NewGuid(), ownerId, "admin");

        Guid id = await SubmitAsync(owner, ownerId, ct);
        string item = $"{Root}/{id}";
        string comments = $"{item}/comments";
        (await owner.GetAsync(Root, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.GetAsync(item, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(item, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.GetAsync(comments, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await foreign.GetAsync(item, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await foreign.GetFromJsonAsync<InquiryResponse[]>(Root, ct)).Should().BeEmpty();
        (await other.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct)).Should().BeEmpty();
        (await owner.GetFromJsonAsync<InquiryResponse[]>(Root + "/submitted", ct)).Should().ContainSingle(x => x.Id == id);
        (await staff.GetFromJsonAsync<InquiryResponse[]>(Root + "?status=unknown", ct)).Should().ContainSingle(x => x.Id == id);

        foreach (bool isInternal in new[] { false, true })
        {
            using HttpResponseMessage response = await staff.PostAsJsonAsync(comments,
                new AddInquiryCommentRequest(isInternal ? "private" : "public", isInternal), ct);
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            InquiryCommentCreatedResponse? created = await response.Content.ReadFromJsonAsync<InquiryCommentCreatedResponse>(ct);
            response.Headers.Location!.OriginalString.Should().Be($"{id}/comments/{created!.Id}");
        }

        (await owner.GetFromJsonAsync<InquiryCommentResponse[]>(comments, ct)).Should().ContainSingle(x => x.Content == "public");
        (await staff.GetFromJsonAsync<InquiryCommentResponse[]>(comments, ct))!.Select(x => x.Content).Should().Equal("public", "private");
        (await foreign.GetFromJsonAsync<InquiryCommentResponse[]>(comments, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task StatusChangesCheckTenantAndValidateTransitions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid tenant = Guid.NewGuid();
        Guid user = Guid.NewGuid();
        using HttpClient client = Client(tenant, user, "admin");
        using HttpClient foreign = Client(Guid.NewGuid(), user, "admin");
        Guid id = await SubmitAsync(client, user, ct);
        string path = $"{Root}/{id}/status";
        UpdateInquiryStatusRequest change = new("Reviewed");
        (await foreign.PatchAsJsonAsync(path, change, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PatchAsJsonAsync(path, change, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<InquiryResponse[]>(Root + "?status=New", ct)).Should().BeEmpty();
        using HttpResponseMessage repeat = await client.PatchAsJsonAsync(path, change, ct);
        repeat.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await repeat.Content.ReadAsStringAsync(ct)).Should().Contain(InquiriesErrors.InvalidStatusTransition.Code);
    }

    private static async Task<Guid> SubmitAsync(HttpClient client, Guid user, CancellationToken ct)
    {
        SubmitInquiryRequest body = new("Test", "test@example.com", "555-0100", null, "Web", "Flexible", "April", "Test request");
        using HttpResponseMessage response = await client.PostAsJsonAsync(Root, body, ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement row = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        row.GetProperty("status").GetString().Should().Be("New");
        row.GetProperty("submitterId").GetString().Should().Be(user.ToString());
        row.TryGetProperty("submitterIpAddress", out _).Should().BeFalse();
        return row.GetProperty("id").GetGuid();
    }

    private HttpClient Client(Guid tenantId, Guid userId, string role)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", userId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", tenantId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", role);
        return client;
    }
}
