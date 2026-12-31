using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.Scopes;

[Trait("Category", "Integration")]
public class ApiScopesTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    private IApiScopeRepository ApiScopeRepository => ScopedServices.GetRequiredService<IApiScopeRepository>();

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
