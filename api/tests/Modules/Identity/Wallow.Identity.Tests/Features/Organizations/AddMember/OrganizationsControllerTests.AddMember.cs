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
    public async Task AddMember_ReturnsNoContent()
    {
        Guid memberId = Guid.NewGuid();
        AddMemberRequest request = new(memberId, "manager");

        ActionResult result = await _controller.AddMember(_tenantOrgId, request, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _orgService.Received(1).AddMemberAsync(_tenantOrgId, memberId, "manager", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddMember_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();
        AddMemberRequest request = new(Guid.NewGuid(), "user");

        ActionResult result = await _controller.AddMember(otherOrgId, request, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().AddMemberAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
