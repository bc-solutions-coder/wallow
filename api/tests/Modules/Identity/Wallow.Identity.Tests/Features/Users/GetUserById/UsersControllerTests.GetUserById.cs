using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerTests
{
    [Fact]
    public async Task GetUserById_WhenFound_ReturnsOkWithUser()
    {
        Guid userId = Guid.NewGuid();
        UserDto user = new(userId, "a@test.com", "Alice", "Smith", true, _userRole);
        _userManagement.GetUserByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns(user);
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_testTenantGuid, "Test Org", null, 1) });

        ActionResult<UserDto> result = await _controller.GetUserById(userId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        UserDto response = ok.Value.Should().BeOfType<UserDto>().Subject;
        response.Id.Should().Be(userId);
    }

    [Fact]
    public async Task GetUserById_WhenNotFound_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        _userManagement.GetUserByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns((UserDto?)null);

        ActionResult<UserDto> result = await _controller.GetUserById(userId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }
}
