using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task GetAll_ReturnsOkFilteredToCurrentTenant()
    {
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationDto(_tenantOrgId, "Tenant Org", "tenant.com", 5));

        ActionResult<IReadOnlyList<OrganizationDto>> result = await _controller.GetAll(null, 0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        IReadOnlyList<OrganizationDto> response = ok.Value.Should().BeAssignableTo<IReadOnlyList<OrganizationDto>>().Subject;
        response.Should().HaveCount(1);
        response[0].Id.Should().Be(_tenantOrgId);
    }

    [Theory]
    [InlineData("Acme", 0, 20, 1)]
    [InlineData("Other", 0, 20, 0)]
    [InlineData(null, 1, 20, 0)]
    [InlineData(null, 0, 0, 0)]
    public async Task GetAll_PagesOnlyTheResolvedTenant(string? search, int offset, int limit, int count)
    {
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationDto(_tenantOrgId, "Acme", null, 5));

        ActionResult<IReadOnlyList<OrganizationDto>> result = await _controller.GetAll(search, offset, limit, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeAssignableTo<IReadOnlyList<OrganizationDto>>().Subject.Should().HaveCount(count);
        await _orgService.DidNotReceiveWithAnyArgs().GetOrganizationsAsync(default, default, default, TestContext.Current.CancellationToken);
    }
}
