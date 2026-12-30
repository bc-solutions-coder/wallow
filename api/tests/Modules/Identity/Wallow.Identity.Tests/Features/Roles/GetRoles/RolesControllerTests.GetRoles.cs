using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity.Authorization;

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
