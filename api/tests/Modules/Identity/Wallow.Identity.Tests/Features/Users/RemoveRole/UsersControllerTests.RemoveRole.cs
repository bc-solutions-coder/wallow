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
    public async Task RemoveRole_ReturnsNoContent()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_testTenantGuid, "Test Org", null, 1) });

        ActionResult result = await _controller.RemoveRole(userId, "admin", CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).RemoveRoleAsync(userId, _testTenantGuid, "admin", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
