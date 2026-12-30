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
    public async Task RemoveRole_WhenUserNotInTenant_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto>());

        ActionResult result = await _controller.RemoveRole(userId, "admin", CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _userManagement.DidNotReceive().RemoveRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveRole_WhenUserInTenant_PassesCorrectRoleNameToService()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_tenantGuid, "Test Org", null, 1) });

        ActionResult result = await _controller.RemoveRole(userId, "editor", CancellationToken.None, _tenantGuid);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).RemoveRoleAsync(userId, _tenantGuid, "editor", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
