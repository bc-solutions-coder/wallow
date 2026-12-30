using System.Net;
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

    private static HttpClient CreateAdminClient(WebApplicationFactory<Program> factory)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", TestConstants.AdminUserId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        return client;
    }
}
