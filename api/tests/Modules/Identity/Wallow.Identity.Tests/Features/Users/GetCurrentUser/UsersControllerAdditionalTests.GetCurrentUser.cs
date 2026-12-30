using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;
using WallowClaims = Wallow.Shared.Kernel.Extensions.ClaimsPrincipalExtensions;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class UsersControllerAdditionalTests
{
    [Fact]
    public void GetCurrentUser_ReturnsExactRoleAndPermissionCounts()
    {
        ActionResult<CurrentUserResponse> result = _controller.GetCurrentUser();

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        CurrentUserResponse response = ok.Value.Should().BeOfType<CurrentUserResponse>().Subject;
        response.Id.Should().Be(_userId);
        response.Email.Should().Be("current@example.com");
        response.FirstName.Should().Be("Current");
        response.LastName.Should().Be("User");
        response.Roles.Should().HaveCount(2);
        response.Roles.Should().BeEquivalentTo(_expectedRoles);
        response.Permissions.Should().HaveCount(3);
        response.Permissions.Should().BeEquivalentTo(_expectedPermissions);
        response.IsGlobalAdmin.Should().BeFalse("organization roles never grant the platform's own authority");
    }

    [Fact]
    public void GetCurrentUser_WithGlobalAdminClaim_CarriesTheAuthority()
    {
        ClaimsPrincipal globalAdmin = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString()),
            new Claim(ClaimTypes.Email, "operator@example.com"),
            new Claim(WallowClaims.GlobalAdminClaimType, "true")
        }, "TestAuth"));
        _controller.ControllerContext.HttpContext = new DefaultHttpContext { User = globalAdmin };

        ActionResult<CurrentUserResponse> result = _controller.GetCurrentUser();

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        CurrentUserResponse response = ok.Value.Should().BeOfType<CurrentUserResponse>().Subject;
        response.IsGlobalAdmin.Should().BeTrue();
    }
}
