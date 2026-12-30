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
    [Fact]
    public async Task RemoveMember_ReturnsNoContent()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.RemoveMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _orgService.Received(1).RemoveMemberAsync(_tenantOrgId, memberId, Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveMember_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.RemoveMember(otherOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().RemoveMemberAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
