using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerTests
{
    [Fact]
    public async Task AssignRole_ReturnsNoContent()
    {
        Guid userId = Guid.NewGuid();
        AssignRoleRequest request = new("admin");
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_testTenantGuid, "Test Org", null, 1) });

        ActionResult result = await _controller.AssignRole(userId, request, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).AssignRoleAsync(userId, _testTenantGuid, "admin", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
