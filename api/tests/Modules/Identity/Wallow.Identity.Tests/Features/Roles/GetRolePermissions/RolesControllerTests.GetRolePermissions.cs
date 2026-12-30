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
    public void GetRolePermissions_ReturnsPermissionsForRole()
    {
        IReadOnlyCollection<string> permissions = new[] { PermissionType.UsersRead, PermissionType.UsersCreate };
        _rolePermissionLookup.GetPermissions(Arg.Is<IEnumerable<string>>(r => r.Contains("admin")))
            .Returns(permissions);

        ActionResult result = _controller.GetRolePermissions("admin");

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().NotBeNull();
    }

    [Fact]
    public void GetRolePermissions_WithNoPermissions_ReturnsEmptyList()
    {
        _rolePermissionLookup.GetPermissions(Arg.Any<IEnumerable<string>>())
            .Returns([]);

        ActionResult result = _controller.GetRolePermissions("guest");

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().NotBeNull();
    }
}
