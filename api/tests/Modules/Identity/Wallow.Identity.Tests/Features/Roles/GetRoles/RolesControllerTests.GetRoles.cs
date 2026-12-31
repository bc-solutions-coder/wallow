using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class RolesControllerTests
{
    [Fact]
    public async Task GetRoles_ReturnsRolesFromDatabase()
    {
        List<WallowRole> roles =
        [
            new WallowRole { Name = "admin" },
            new WallowRole { Name = "user" }
        ];
        _roleManager.Roles.Returns(new TestAsyncEnumerable<WallowRole>(roles));

        ActionResult result = await _controller.GetRoles(CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().NotBeNull();
    }
}
