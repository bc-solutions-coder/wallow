using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerAdditionalTests
{
    [Fact]
    public async Task GetUserById_WhenUserNotInTenant_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        UserDto user = new(userId, "a@test.com", "Alice", "Smith", true, []);
        _userManagement.GetUserByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns(user);
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(Guid.NewGuid(), "Other Org", null, 1) });

        ActionResult<UserDto> result = await _controller.GetUserById(userId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetUserById_WhenUserHasNoOrganizations_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        UserDto user = new(userId, "a@test.com", "Alice", "Smith", true, []);
        _userManagement.GetUserByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns(user);
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto>());

        ActionResult<UserDto> result = await _controller.GetUserById(userId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetUserById_WhenUserExistsAndBelongsToTenant_ReturnsOkWithAllFields()
    {
        Guid userId = Guid.NewGuid();
        UserDto user = new(userId, "alice@test.com", "Alice", "Smith", true, _adminUserRoles);
        _userManagement.GetUserByIdAsync(userId, Arg.Any<CancellationToken>())
            .Returns(user);
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_tenantGuid, "Test Org", null, 5) });

        ActionResult<UserDto> result = await _controller.GetUserById(userId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        UserDto dto = ok.Value.Should().BeOfType<UserDto>().Subject;
        dto.Id.Should().Be(userId);
        dto.Email.Should().Be("alice@test.com");
        dto.FirstName.Should().Be("Alice");
        dto.LastName.Should().Be("Smith");
        dto.Enabled.Should().BeTrue();
        dto.Roles.Should().BeEquivalentTo(_adminUserRoles);
    }
}
