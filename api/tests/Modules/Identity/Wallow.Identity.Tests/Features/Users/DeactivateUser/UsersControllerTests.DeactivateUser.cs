using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerTests
{
    [Fact]
    public async Task DeactivateUser_ReturnsNoContent()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_testTenantGuid, "Test Org", null, 1) });

        ActionResult result = await _controller.DeactivateUser(userId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).DeactivateUserAsync(userId, Arg.Any<CancellationToken>());
    }
}
