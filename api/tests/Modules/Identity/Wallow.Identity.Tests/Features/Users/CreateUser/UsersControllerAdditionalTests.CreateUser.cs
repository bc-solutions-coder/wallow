using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerAdditionalTests
{
    [Fact]
    public async Task CreateUser_AddsMemberToCorrectTenant()
    {
        Guid newUserId = Guid.NewGuid();
        CreateUserRequest request = new("new@test.com", "New", "User", "password123");
        _userManagement.CreateUserAsync("new@test.com", "New", "User", "password123", Arg.Any<CancellationToken>())
            .Returns(newUserId);
        _userManagement.GetUserByIdAsync(newUserId, Arg.Any<CancellationToken>())
            .Returns(new UserDto(newUserId, "new@test.com", "New", "User", true, []));

        await _controller.CreateUser(request, CancellationToken.None);

        await _organizationService.Received(1).AddMemberAsync(_tenantGuid, newUserId, "user", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
