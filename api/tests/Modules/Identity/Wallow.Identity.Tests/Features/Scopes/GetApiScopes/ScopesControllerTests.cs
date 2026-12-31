using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public class ScopesControllerTests
{
    private readonly IApiScopeRepository _apiScopeRepository;
    private readonly ScopesController _controller;

    public ScopesControllerTests()
    {
        _apiScopeRepository = Substitute.For<IApiScopeRepository>();
        _controller = new ScopesController(_apiScopeRepository);
    }

    #region List

    [Fact]
    public async Task List_WithNoCategory_ReturnsAllScopes()
    {
        List<ApiScope> scopes =
        [
            ApiScope.Create("billing:read", "Read Billing", "Billing", "Read billing data"),
            ApiScope.Create("billing:write", "Write Billing", "Billing", "Write billing data", true),
            ApiScope.Create("accounts:manage", "Manage Accounts", "Identity", platformOnly: true)
        ];
        _apiScopeRepository.GetAllAsync(null, Arg.Any<CancellationToken>())
            .Returns(scopes);

        ActionResult<IReadOnlyList<ApiScopeDto>> result = await _controller.List(null, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<ApiScopeDto> response = ok.Value.Should().BeOfType<List<ApiScopeDto>>().Subject;
        response.Select(scope => scope.Code).Should().Equal("billing:read", "billing:write", "accounts:manage");
        response.Select(scope => scope.PlatformOnly).Should().Equal(false, false, true);
        response[0].Id.Should().Be(scopes[0].Id);
        response[0].DisplayName.Should().Be("Read Billing");
        response[0].Category.Should().Be("Billing");
        response[0].Description.Should().Be("Read billing data");
        response[0].IsDefault.Should().BeFalse();
        response[1].IsDefault.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Billing")]
    [InlineData("Unknown")]
    public async Task List_PassesCategoryAndCancellationToOneCatalogRead(string? category)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _apiScopeRepository.GetAllAsync(category, ct).Returns([]);

        await _controller.List(category, ct);

        await _apiScopeRepository.Received(1).GetAllAsync(category, ct);
        _apiScopeRepository.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task List_WhenEmpty_ReturnsEmptyList()
    {
        _apiScopeRepository.GetAllAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns([]);

        ActionResult<IReadOnlyList<ApiScopeDto>> result = await _controller.List(null, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<ApiScopeDto> response = ok.Value.Should().BeOfType<List<ApiScopeDto>>().Subject;
        response.Should().BeEmpty();
    }

    #endregion
}
