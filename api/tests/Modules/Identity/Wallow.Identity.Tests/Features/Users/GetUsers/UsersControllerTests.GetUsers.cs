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
    public async Task GetUsers_ReturnsOkWithUserList()
    {
        List<UserSearchItem> items =
        [
            new UserSearchItem(Guid.NewGuid(), "a@test.com", "Alice", "Smith", true, _userRole),
            new UserSearchItem(Guid.NewGuid(), "b@test.com", "Bob", "Jones", true, _adminRole)
        ];
        _userQueryService.SearchUsersAsync(_testTenantGuid, null, 0, 20, Arg.Any<CancellationToken>())
            .Returns(new UserSearchPageResult(items, 2, 0, 20));

        ActionResult<PagedResult<UserDto>> result = await _controller.GetUsers(null, 0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        PagedResult<UserDto> response = ok.Value.Should().BeOfType<PagedResult<UserDto>>().Subject;
        response.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetUsers_WithSearchFilter_FiltersResults()
    {
        List<UserSearchItem> items =
        [
            new UserSearchItem(Guid.NewGuid(), "alice@test.com", "Alice", "Smith", true, _userRole)
        ];
        _userQueryService.SearchUsersAsync(_testTenantGuid, "alice", 0, 10, Arg.Any<CancellationToken>())
            .Returns(new UserSearchPageResult(items, 1, 0, 10));

        ActionResult<PagedResult<UserDto>> result = await _controller.GetUsers("alice", 0, 10, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        PagedResult<UserDto> response = ok.Value.Should().BeOfType<PagedResult<UserDto>>().Subject;
        response.Items.Should().HaveCount(1);
        response.Items[0].Email.Should().Be("alice@test.com");
    }
}
