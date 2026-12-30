using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Pagination;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerTests
{
    [Fact]
    public async Task CreateUser_WithValidRequest_ReturnsCreatedAtAction()
    {
        Guid newUserId = Guid.NewGuid();
        CreateUserRequest request = new("new@test.com", "New", "User", "password123");
        UserDto createdUser = new(newUserId, "new@test.com", "New", "User", true, []);
        _userManagement.CreateUserAsync("new@test.com", "New", "User", "password123", Arg.Any<CancellationToken>())
            .Returns(newUserId);
        _userManagement.GetUserByIdAsync(newUserId, Arg.Any<CancellationToken>())
            .Returns(createdUser);

        ActionResult result = await _controller.CreateUser(request, CancellationToken.None);

        CreatedAtActionResult created = result.Should().BeOfType<CreatedAtActionResult>().Subject;
        created.ActionName.Should().Be(nameof(UsersController.GetUserById));
        created.RouteValues!["id"].Should().Be(newUserId);
        UserDto responseUser = created.Value.Should().BeOfType<UserDto>().Subject;
        responseUser.Email.Should().Be("new@test.com");
    }

    [Fact]
    public async Task CreateUser_PassesCorrectFieldsToService()
    {
        Guid newUserId = Guid.NewGuid();
        CreateUserRequest request = new("test@test.com", "First", "Last", "pass");
        _userManagement.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(newUserId);
        _userManagement.GetUserByIdAsync(newUserId, Arg.Any<CancellationToken>())
            .Returns(new UserDto(newUserId, "test@test.com", "First", "Last", true, []));

        await _controller.CreateUser(request, CancellationToken.None);

        await _userManagement.Received(1).CreateUserAsync("test@test.com", "First", "Last", "pass", Arg.Any<CancellationToken>());
    }
}
