using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task GetMembers_ReturnsOkWithMemberList()
    {
        List<UserDto> members =
        [
            new UserDto(Guid.NewGuid(), "a@test.com", "Alice", "Smith", true, _userRole)
        ];
        _orgService.GetMembersAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(members);

        ActionResult<IReadOnlyList<UserDto>> result = await _controller.GetMembers(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        IReadOnlyList<UserDto> response = ok.Value.Should().BeAssignableTo<IReadOnlyList<UserDto>>().Subject;
        response.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetMembers_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();

        ActionResult<IReadOnlyList<UserDto>> result = await _controller.GetMembers(otherOrgId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().GetMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
