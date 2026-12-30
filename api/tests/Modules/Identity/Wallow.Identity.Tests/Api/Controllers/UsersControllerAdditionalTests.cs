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

    #region DeactivateUser

    [Fact]
    public async Task DeactivateUser_WhenUserNotInTenant_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(Guid.NewGuid(), "Other Org", null, 1) });

        ActionResult result = await _controller.DeactivateUser(userId, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _userManagement.DidNotReceive().DeactivateUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeactivateUser_WhenUserInTenant_CallsServiceAndReturnsNoContent()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_tenantGuid, "Test Org", null, 3) });

        ActionResult result = await _controller.DeactivateUser(userId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).DeactivateUserAsync(userId, Arg.Any<CancellationToken>());
    }

    #endregion

    #region ActivateUser

    [Fact]
    public async Task ActivateUser_WhenUserNotInTenant_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto>());

        ActionResult result = await _controller.ActivateUser(userId, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _userManagement.DidNotReceive().ActivateUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ActivateUser_WhenUserInTenant_CallsServiceAndReturnsNoContent()
    {
        Guid userId = Guid.NewGuid();
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_tenantGuid, "Test Org", null, 2) });

        ActionResult result = await _controller.ActivateUser(userId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).ActivateUserAsync(userId, Arg.Any<CancellationToken>());
    }

    #endregion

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

    #region AssignRole

    [Fact]
    public async Task AssignRole_WhenUserNotInTenant_ReturnsNotFound()
    {
        Guid userId = Guid.NewGuid();
        AssignRoleRequest request = new("admin");
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto>());

        ActionResult result = await _controller.AssignRole(userId, request, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _userManagement.DidNotReceive().AssignRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AssignRole_WhenUserInTenant_PassesCorrectRoleNameToService()
    {
        Guid userId = Guid.NewGuid();
        AssignRoleRequest request = new("manager");
        _organizationService.GetUserOrganizationsAsync(userId, Arg.Any<CancellationToken>())
            .Returns(new List<OrganizationDto> { new(_tenantGuid, "Test Org", null, 1) });

        ActionResult result = await _controller.AssignRole(userId, request, CancellationToken.None, _tenantGuid);

        result.Should().BeOfType<NoContentResult>();
        await _userManagement.Received(1).AssignRoleAsync(userId, _tenantGuid, "manager", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    #endregion

    #region RemoveRole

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

    #endregion

    #region CreateUser

    [Fact]
    public async Task CreateUser_AddsMemberToCorrectTenant()
    {
        Guid newUserId = Guid.NewGuid();
        CreateUserRequest request = new("new@test.com", "New", "User", "password123");
        _userManagement.CreateUserAsync("new@test.com", "New", "User", "password123", Arg.Any<CancellationToken>())
            .Returns(newUserId);
        _userManagement.GetUserByIdAsync(newUserId, Arg.Any<CancellationToken>())
            .Returns(new UserDto(newUserId, "new@test.com", "New", "User", true, []));

        await _controller.CreateUser(request, CancellationToken.None);

        await _organizationService.Received(1).AddMemberAsync(_tenantGuid, newUserId, "user", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    #endregion
}
