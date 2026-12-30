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
    private static readonly string[] _userRole = ["user"];
    private readonly IOrganizationService _orgService;
    private readonly IMembershipReviewService _membershipReview;
    private readonly ITenantContext _tenantContext;
    private readonly IOrganizationAccessPolicy _accessPolicy;
    private readonly OrganizationsController _controller;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _tenantOrgId = Guid.NewGuid();

    public OrganizationsControllerTests()
    {
        _orgService = Substitute.For<IOrganizationService>();
        _membershipReview = Substitute.For<IMembershipReviewService>();
        _tenantContext = Substitute.For<ITenantContext>();
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantOrgId));
        _accessPolicy = Substitute.For<IOrganizationAccessPolicy>();
        _controller = new OrganizationsController(_orgService, _membershipReview, _tenantContext, _accessPolicy);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString()),
            new Claim(ClaimTypes.Email, "creator@test.com")
        }, "TestAuth"));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
    }

    #region MembershipReview

    // Forward the authenticated reviewer as the audit actor.

    #endregion
}
