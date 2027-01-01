using System.Net;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration;

/// <summary>
/// Checks Identity API-key middleware and Notifications job registration.
/// </summary>
[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class ModuleGatedPipelineTests(WallowApiFactory factory)
    : WallowIntegrationTestBase(factory)
{
    /// <summary>
    /// Enabled Storage route used to probe the middleware pipeline.
    /// </summary>
    private const string StorageConfigPath = "/storage/config";

    private const string BogusApiKey = "wallow_not-a-real-key";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Identity_RejectsInvalidApiKeyEvenWithBearerCredentials(bool withBearer)
    {
        using HttpClient client = withBearer ? CreateAdminClient(Factory) : Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", BogusApiKey);

        using HttpResponseMessage response = await client.GetAsync(StorageConfigPath, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Identity_IssuesAndRevokesAKeyAcrossIndependentRequests()
    {
        const string path = "/identity/auth/keys";
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient owner = CreateAdminClient(Factory);
        using HttpResponseMessage created = await owner.PostAsJsonAsync(path, new { name = "Pipeline test" }, ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        ApiKeyCreatedResponse key = (await created.Content.ReadFromJsonAsync<ApiKeyCreatedResponse>(ct))!;

        using HttpClient consumer = Factory.CreateClient();
        consumer.DefaultRequestHeaders.Add("X-Api-Key", key.ApiKey);
        using HttpResponseMessage accepted = await consumer.GetAsync(StorageConfigPath, ct);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpRequestMessage mixed = new(HttpMethod.Get, StorageConfigPath);
        mixed.Headers.Add("X-Api-Key", key.ApiKey);
        using HttpResponseMessage ambiguous = await owner.SendAsync(mixed, ct);
        ambiguous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        List<ApiKeyResponse>? listed = await owner.GetFromJsonAsync<List<ApiKeyResponse>>(path, ct);
        listed.Should().ContainSingle(item => item.KeyId == key.KeyId).Which.LastUsedAt.Should().NotBeNull();

        using HttpResponseMessage deleted = await owner.DeleteAsync($"{path}/{key.KeyId}", ct);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using HttpResponseMessage denied = await consumer.GetAsync(StorageConfigPath, ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void LegacyEmailRetries_AreRetiredEvenWhenNotificationsAreEnabled()
    {
        IRecurringJobManager manager = Factory.Services.GetRequiredService<IRecurringJobManager>();
        manager.AddOrUpdate<RetryFailedEmailsJob>("retry-failed-emails",
            job => job.ExecuteAsync(CancellationToken.None), Cron.Never());
        using IStorageConnection previous = Factory.Services.GetRequiredService<JobStorage>().GetConnection();
        previous.GetRecurringJobs().Should().Contain(job => job.Id == "retry-failed-emails");

        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("FeatureManagement:Modules.Notifications", "true"));
        using IStorageConnection connection = host.Services.GetRequiredService<JobStorage>().GetConnection();

        IEnumerable<string> recurringJobIds = connection.GetRecurringJobs().Select(job => job.Id);

        recurringJobIds.Should().Contain(
            "system-heartbeat",
            "the ungated job next to it must be here, otherwise this assertion proves nothing");
        recurringJobIds.Should().NotContain("retry-failed-emails");
    }

    private static HttpClient CreateAdminClient(WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", TestConstants.AdminUserId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        return client;
    }
}
