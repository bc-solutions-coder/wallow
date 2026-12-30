using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerAdditionalTests
{
    [Fact]
    public async Task AssignRole_WhenUserNotInTenant_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        AssignRoleRequest request = new("admin");
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto>());

        ActionResult result = await _controller.AssignRole(userId, request, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _userManagement.DidNotReceive().AssignRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AssignRole_WhenUserInTenant_PassesCorrectRoleNameToService()
    {
        Guid userId = Guid.NewGuid();
        AssignRoleRequest request = new("manager");
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_tenantGuid, "Test Org", null, 1) });

        ActionResult result = await _controller.AssignRole(userId, request, CancellationToken.None, _tenantGuid);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).AssignRoleAsync(userId, _tenantGuid, "manager", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
