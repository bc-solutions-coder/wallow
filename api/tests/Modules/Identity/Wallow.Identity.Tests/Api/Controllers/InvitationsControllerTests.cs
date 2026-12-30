using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class InvitationsControllerTests
{
    private readonly IInvitationService _invitationService;
    private readonly IInvitationRepository _invitationRepository;
    private readonly ITenantContext _tenantContext;
    private readonly InvitationsController _controller;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly TenantId _tenantId = TenantId.New();

    public InvitationsControllerTests()
    {
        _invitationService = Substitute.For<IInvitationService>();
        _invitationRepository = Substitute.For<IInvitationRepository>();
        _tenantContext = Substitute.For<ITenantContext>();
        _tenantContext.TenantId.Returns(_tenantId);

        _controller = new InvitationsController(_invitationService, _invitationRepository, _tenantContext);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString())
        }, "test"));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
    }

    private Invitation CreateTestInvitation(string email = "test@example.com")
    {
        return Invitation.Create(
            _tenantId, email, DateTimeOffset.UtcNow.AddDays(7), _userId, TimeProvider.System);
    }
}
