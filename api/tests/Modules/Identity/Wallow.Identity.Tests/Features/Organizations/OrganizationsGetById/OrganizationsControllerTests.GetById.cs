using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task GetById_WhenFound_ReturnsOk()
    {
        OrganizationDto org = new(_tenantOrgId, "Acme Corp", "acme.com", 10);
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(org);

        ActionResult<OrganizationDto> result = await _controller.GetById(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        OrganizationDto response = ok.Value.Should().BeOfType<OrganizationDto>().Subject;
        response.Id.Should().Be(_tenantOrgId);
        response.Name.Should().Be("Acme Corp");
    }

    [Fact]
    public async Task GetById_WhenNotFound_ReturnsNotFound()
    {
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns((OrganizationDto?)null);

        ActionResult<OrganizationDto> result = await _controller.GetById(_tenantOrgId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetById_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();

        ActionResult<OrganizationDto> result = await _controller.GetById(otherOrgId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().GetOrganizationByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
