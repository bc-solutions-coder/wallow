using System.Data.Common;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.Scopes;

[Trait("Category", "Integration")]
public class ApiScopesTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    private IApiScopeRepository ApiScopeRepository => ScopedServices.GetRequiredService<IApiScopeRepository>();

    [Fact]
    public async Task CatalogChecksScopeReadBeforeOneGlobalQueryPerAuthorizedRequest()
    {
        const string path = "/v1/identity/scopes";
        CancellationToken ct = TestContext.Current.CancellationToken;
        CatalogReads reads = new();
        using WebApplicationFactory<Program> host = Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.ConfigureDbContext<IdentityDbContext>(
                options => options.AddInterceptors(reads), ServiceLifetime.Singleton)));
        using HttpClient client = host.CreateClient();
        int before = reads.Count;
        using HttpResponseMessage anonymous = await client.GetAsync(path, ct);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add("X-Test-Roles", "user");
        using HttpResponseMessage denied = await client.GetAsync(path, ct);
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        reads.Count.Should().Be(before);

        client.DefaultRequestHeaders.Remove("X-Test-Roles");
        client.DefaultRequestHeaders.Add("X-Test-Roles", "admin");
        IReadOnlyList<ApiScope> catalog = await ApiScopeRepository.GetAllAsync(ct: ct);
        foreach (string? category in new string?[] { null, "", "  ", "Identity", "Unknown" })
        {
            client.DefaultRequestHeaders.Remove("X-Test-Tenant-Id");
            client.DefaultRequestHeaders.Add("X-Test-Tenant-Id", Guid.NewGuid().ToString());
            string url = category is null ? path : $"{path}?category={Uri.EscapeDataString(category)}";
            List<ApiScopeDto>? actual = await client.GetFromJsonAsync<List<ApiScopeDto>>(url, ct);
            before++;
            reads.Count.Should().Be(before);
            actual.Should().Equal(catalog
                .Where(scope => string.IsNullOrWhiteSpace(category) || scope.Category == category)
                .Select(ApiScopeDto.From));
        }
    }

    private sealed class CatalogReads : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("api_scopes", StringComparison.Ordinal))
            {
                Count++;
            }

            return new(result);
        }
    }

    [Fact]
    public async Task Should_List_All_Available_Scopes()
    {
        IReadOnlyList<ApiScope> scopes = await ApiScopeRepository.GetAllAsync(ct: TestContext.Current.CancellationToken);

        scopes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Should_List_Scopes_Via_API()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpResponseMessage response = await Client.GetAsync("/identity/scopes", ct);

        response.IsSuccessStatusCode.Should().BeTrue();
        List<ApiScopeDto>? scopes = await response.Content.ReadFromJsonAsync<List<ApiScopeDto>>(cancellationToken: ct);
        scopes.Should().NotBeNullOrEmpty();
        scopes.Should().ContainSingle(scope => scope.Code == "users.manage" && scope.PlatformOnly);
        scopes.Should().ContainSingle(scope => scope.Code == "users.read" && !scope.PlatformOnly);
        scopes.Should().Equal(scopes!.OrderBy(scope => scope.Category, StringComparer.Ordinal)
            .ThenBy(scope => scope.Code, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Should_Filter_Scopes_By_Category()
    {
        IReadOnlyList<ApiScope> filteredScopes = await ApiScopeRepository.GetAllAsync("Identity", TestContext.Current.CancellationToken);

        filteredScopes.Should().NotBeEmpty();
        filteredScopes.Should().OnlyContain(scope => scope.Category == "Identity");
    }

    [Fact]
    public async Task Should_Filter_Scopes_By_Category_Via_API()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        IReadOnlyList<ApiScope> catalog = await ApiScopeRepository.GetAllAsync(ct: ct);
        using HttpResponseMessage response = await Client.GetAsync("/identity/scopes?category=Identity", ct);

        response.IsSuccessStatusCode.Should().BeTrue();
        List<ApiScopeDto>? scopes = await response.Content.ReadFromJsonAsync<List<ApiScopeDto>>(cancellationToken: ct);
        scopes.Should().NotBeNullOrEmpty();
        scopes.Should().OnlyContain(scope => scope.Category == "Identity");
        scopes!.Select(scope => scope.Code).Should().Equal(catalog
            .Where(scope => scope.Category == "Identity").Select(scope => scope.Code));

        List<ApiScopeDto>? wrongCase = await Client.GetFromJsonAsync<List<ApiScopeDto>>("/identity/scopes?category=identity", ct);
        wrongCase.Should().BeEmpty();
    }

    [Fact]
    public async Task Should_Include_Scope_Metadata()
    {
        IReadOnlyList<ApiScope> scopes = await ApiScopeRepository.GetAllAsync(ct: TestContext.Current.CancellationToken);

        scopes.Should().NotBeEmpty();
        ApiScope firstScope = scopes[0];
        firstScope.DisplayName.Should().NotBeNullOrWhiteSpace();
        firstScope.Category.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Should_Identify_Default_Scopes()
    {
        IReadOnlyList<ApiScope> scopes = await ApiScopeRepository.GetAllAsync(ct: TestContext.Current.CancellationToken);

        scopes.Should().Contain(s => s.IsDefault);
    }

    [Fact]
    public async Task Should_Return_Consistent_Scope_List()
    {
        IReadOnlyList<ApiScope> firstCall = await ApiScopeRepository.GetAllAsync(ct: TestContext.Current.CancellationToken);
        IReadOnlyList<ApiScope> secondCall = await ApiScopeRepository.GetAllAsync(ct: TestContext.Current.CancellationToken);

        firstCall.Select(s => s.Code).Should().BeEquivalentTo(secondCall.Select(s => s.Code));
    }
}
