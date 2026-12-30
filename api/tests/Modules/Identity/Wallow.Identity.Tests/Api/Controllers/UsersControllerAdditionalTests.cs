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
    private static readonly string[] _adminUserRoles = ["admin", "user"];
    private static readonly string[] _expectedRoles = ["admin", "manager"];
    private static readonly string[] _expectedPermissions = ["users.read", "users.write", "roles.update"];
    private static readonly Guid _tenantGuid = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly IUserManagementService _userManagement;
    private readonly IOrganizationService _organizationService;
    private readonly IUserQueryService _userQueryService;
    private readonly UsersController _controller;

    public UsersControllerAdditionalTests()
    {
        _userManagement = Substitute.For<IUserManagementService>();
        _organizationService = Substitute.For<IOrganizationService>();
        _userQueryService = Substitute.For<IUserQueryService>();
        ITenantContext tenantContext = Substitute.For<ITenantContext>();
        tenantContext.TenantId.Returns(new TenantId(_tenantGuid));
        _controller = new UsersController(_userManagement, _organizationService, _userQueryService, tenantContext);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString()),
            new Claim(ClaimTypes.Email, "current@example.com"),
            new Claim(ClaimTypes.GivenName, "Current"),
            new Claim(ClaimTypes.Surname, "User"),
            new Claim(ClaimTypes.Role, "admin"),
            new Claim(ClaimTypes.Role, "manager"),
            new Claim("permission", "users.read"),
            new Claim("permission", "users.write"),
            new Claim("permission", "roles.update")
        }, "TestAuth"));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
    }

    [Fact]
    public async Task RoleWrites_StaleOrganization_RejectBothActionsEvenForASharedMember()
    {
        Guid previous = Guid.NewGuid();
        Guid target = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(target, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(previous, "First", null, 1), new(_tenantGuid, "Second", null, 1) });

        ActionResult assign = await _controller.AssignRole(target, new("manager"), CancellationToken.None, previous);
        ActionResult remove = await _controller.RemoveRole(target, "manager", CancellationToken.None, previous);

        foreach (ActionResult result in new[] { assign, remove })
        {
            ProblemResult problem = result.Should().BeOfType<ProblemResult>().Which;
            problem.StatusCode.Should().Be(StatusCodes.Status409Conflict);
            problem.Code.Should().Be("Identity.ActiveOrganizationChanged");
        }

        await _userManagement.DidNotReceive().AssignRoleAsync(target, Arg.Any<Guid>(), "manager", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _userManagement.DidNotReceive().RemoveRoleAsync(target, Arg.Any<Guid>(), "manager", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
