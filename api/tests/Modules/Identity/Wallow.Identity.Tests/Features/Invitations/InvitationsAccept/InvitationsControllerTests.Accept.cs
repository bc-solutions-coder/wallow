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
    [Fact]
    public async Task Accept_ReturnsNoContent()
    {
        ActionResult result = await _controller.Accept("some-token", CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _invitationService.Received(1).AcceptInvitationAsync("some-token", _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Accept_PassesCorrectTokenAndUserId_ToService()
    {
        await _controller.Accept("accept-token-xyz", CancellationToken.None);

        await _invitationService.Received(1).AcceptInvitationAsync(
            "accept-token-xyz", _userId, Arg.Any<CancellationToken>());
    }
}
