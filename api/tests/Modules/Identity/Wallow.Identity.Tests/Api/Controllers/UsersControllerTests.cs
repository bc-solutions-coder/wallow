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
    private static readonly string[] _userRole = ["user"];
    private static readonly string[] _adminRole = ["admin"];
    private static readonly Guid _testTenantGuid = Guid.NewGuid();
    private readonly IUserManagementService _userManagement;
    private readonly IOrganizationService _organizationService;
    private readonly IUserQueryService _userQueryService;
    private readonly UsersController _controller;
    private readonly Guid _userId = Guid.NewGuid();

    public UsersControllerTests()
    {
        _userManagement = Substitute.For<IUserManagementService>();
        _organizationService = Substitute.For<IOrganizationService>();
        _userQueryService = Substitute.For<IUserQueryService>();
        ITenantContext tenantContext = Substitute.For<ITenantContext>();
        tenantContext.TenantId.Returns(new TenantId(_testTenantGuid));
        _controller = new UsersController(_userManagement, _organizationService, _userQueryService, tenantContext);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString()),
            new Claim(ClaimTypes.Email, "test@example.com"),
            new Claim(ClaimTypes.GivenName, "Test"),
            new Claim(ClaimTypes.Surname, "User"),
            new Claim(ClaimTypes.Role, "admin"),
            new Claim(ClaimTypes.Role, "user"),
            new Claim("permission", "users.read"),
            new Claim("permission", "users.write")
        }, "TestAuth"));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
    }
}
