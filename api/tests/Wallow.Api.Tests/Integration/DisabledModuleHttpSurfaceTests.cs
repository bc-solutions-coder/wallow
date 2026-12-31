using System.Net;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration;

/// <summary>
/// Checks route and OpenAPI removal for disabled modules, with enabled-module controls.
/// UseSetting supplies flags before module registration reads them.
/// </summary>
[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class DisabledModuleHttpSurfaceTests(WallowApiFactory factory)
    : WallowIntegrationTestBase(factory)
{
    private static readonly string[] _optionalModules = ["Branding", "Storage", "Inquiries", "Notifications"];
    private const string ApiKeysPath = "/identity/auth/keys";
    private const string StorageConfigPath = "/storage/config";

    [Fact]
    public async Task DisablingStorage_RemovesItsRouteAndKeepsIdentityKeyManagement()
    {
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("FeatureManagement:Modules.Storage", "false"));
        using HttpClient client = CreateAdminClient(host);

        using HttpResponseMessage storage = await client.GetAsync(StorageConfigPath, TestContext.Current.CancellationToken);
        using HttpResponseMessage keys = await client.GetAsync(ApiKeysPath, TestContext.Current.CancellationToken);

        storage.StatusCode.Should().Be(HttpStatusCode.NotFound);
        keys.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OpenApi_ContainsIdentityKeysAndOmitsDisabledStorage()
    {
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("FeatureManagement:Modules.Storage", "false"));
        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        IOpenApiDocumentProvider provider =
            scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");

        OpenApiDocument document = await provider.GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);

        document.Paths.Keys.Should().Contain(path => path.Contains("identity/auth/keys", StringComparison.Ordinal));
        document.Paths.Keys.Should().NotContain(path => path.Contains("storage/config", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("None")]
    [InlineData("Branding")]
    [InlineData("Storage")]
    [InlineData("Inquiries")]
    [InlineData("Notifications")]
    [InlineData("AllOptional")]
    public async Task SurvivingRoutes_StillResolveTheirDependencies(string disabled)
    {
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(builder =>
        {
            foreach (string module in _optionalModules)
            {
                builder.UseSetting($"FeatureManagement:Modules.{module}",
                    disabled == "AllOptional" || disabled == module ? "false" : "true");
            }
        });

        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = CreateAdminClient(host);
        using HttpResponseMessage context = await client.GetAsync(
            "/identity/auth/authorize-context?returnUrl=%2Fconnect%2Fauthorize%3Fclient_id%3Dunknown%26redirect_uri%3Dhttps%253A%252F%252Fexample.invalid", ct);
        context.StatusCode.Should().Be(HttpStatusCode.NotFound);

        using HttpResponseMessage branding = await client.GetAsync(
            $"/identity/organizations/{Guid.NewGuid()}/clients/unknown/branding", ct);
        branding.StatusCode.Should().Be(HttpStatusCode.NotFound);

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        using IStorageConnection connection = scope.ServiceProvider.GetRequiredService<JobStorage>().GetConnection();
        string[] jobs = connection.GetRecurringJobs().Select(job => job.Id).ToArray();
        jobs.Should().Contain(["system-heartbeat", "openiddict-token-pruning", "expired-invitation-pruning", "session-pruning"]);
        jobs.Contains("retry-failed-emails", StringComparer.Ordinal).Should()
            .Be(disabled is not ("Notifications" or "AllOptional"));
        jobs.Contains("storage-orphaned-object-sweep", StringComparer.Ordinal).Should()
            .Be(disabled is not ("Storage" or "AllOptional"));

        IOpenApiDocumentProvider provider =
            scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        OpenApiDocument document = await provider.GetOpenApiDocumentAsync(ct);
        document.Paths.Keys.Should().Contain(path => path.Contains("identity/auth/authorize-context", StringComparison.Ordinal));
        foreach ((string module, string segment) in new[]
        {
            ("Branding", "/clients/{clientId}/branding"), ("Storage", "/storage/"), ("Inquiries", "/inquiries"), ("Notifications", "/notifications"),
        })
        {
            bool exposed = document.Paths.Keys.Any(path => path.Contains(segment, StringComparison.Ordinal));
            exposed.Should().Be(disabled != module && disabled != "AllOptional", module);
        }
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
