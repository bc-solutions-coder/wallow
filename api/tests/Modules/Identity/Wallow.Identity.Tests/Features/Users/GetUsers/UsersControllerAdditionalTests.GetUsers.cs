using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Pagination;
using WallowClaims = Wallow.Shared.Kernel.Extensions.ClaimsPrincipalExtensions;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerAdditionalTests
{
    [Fact]
    public async Task GetUsers_ReturnsPaginationMetadata()
    {
        List<UserSearchItem> items =
        [
            new(Guid.NewGuid(), "a@test.com", "Alice", "Smith", true, ["user"])
        ];
        _userQueryService.SearchUsersAsync(_tenantGuid, null, 5, 10, Arg.Any<CancellationToken>())
            .Returns(new UserSearchPageResult(items, 25, 5, 10));

        ActionResult<PagedResult<UserDto>> result = await _controller.GetUsers(null, 5, 10, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        PagedResult<UserDto> page = ok.Value.Should().BeOfType<PagedResult<UserDto>>().Subject;
        page.TotalCount.Should().Be(25);
        page.Page.Should().Be(5);
        page.PageSize.Should().Be(10);
        page.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetUsers_MapsAllUserFieldsCorrectly()
    {
        Guid userId = Guid.NewGuid();
        List<UserSearchItem> items =
        [
            new(userId, "mapped@test.com", "Mapped", "User", false, _adminUserRoles)
        ];
        _userQueryService.SearchUsersAsync(_tenantGuid, null, 0, 20, Arg.Any<CancellationToken>())
            .Returns(new UserSearchPageResult(items, 1, 0, 20));

        ActionResult<PagedResult<UserDto>> result = await _controller.GetUsers(null, 0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        PagedResult<UserDto> page = ok.Value.Should().BeOfType<PagedResult<UserDto>>().Subject;
        UserDto dto = page.Items[0];
        dto.Id.Should().Be(userId);
        dto.Email.Should().Be("mapped@test.com");
        dto.FirstName.Should().Be("Mapped");
        dto.LastName.Should().Be("User");
        dto.Enabled.Should().BeFalse();
        dto.Roles.Should().BeEquivalentTo(_adminUserRoles);
    }

    [Fact]
    public async Task GetUsers_WithMaxZero_StillReturnsPage()
    {
        _userQueryService.SearchUsersAsync(_tenantGuid, null, 0, 0, Arg.Any<CancellationToken>())
            .Returns(new UserSearchPageResult([], 0, 0, 0));

        ActionResult<PagedResult<UserDto>> result =
            await _controller.GetUsers(null, 0, 0, CancellationToken.None);

        result.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task GetUsers_SearchByLastName_FiltersResults()
    {
        List<UserSearchItem> items =
        [
            new(Guid.NewGuid(), "bob@test.com", "Bob", "Jones", true, [])
        ];
        _userQueryService.SearchUsersAsync(_tenantGuid, "Jones", 0, 10, Arg.Any<CancellationToken>())
            .Returns(new UserSearchPageResult(items, 1, 0, 10));

        ActionResult<PagedResult<UserDto>> result =
            await _controller.GetUsers("Jones", 0, 10, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        PagedResult<UserDto> page = ok.Value.Should().BeOfType<PagedResult<UserDto>>().Subject;
        page.Items.Should().HaveCount(1);
        page.Items[0].LastName.Should().Be("Jones");
    }
}
