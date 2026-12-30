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
    public async Task Verify_WhenExists_ReturnsOk()
    {
        Invitation invitation = CreateTestInvitation();
        _invitationService.GetInvitationByTokenAsync("valid-token", Arg.Any<CancellationToken>())
            .Returns(invitation);

        ActionResult<InvitationResponse> result = await _controller.Verify("valid-token", CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        InvitationResponse response = ok.Value.Should().BeOfType<InvitationResponse>().Subject;
        response.Email.Should().Be("test@example.com");
    }

    [Fact]
    public async Task Verify_WhenExists_MapsAllFields()
    {
        Invitation invitation = CreateTestInvitation("verify-fields@example.com");
        _invitationService.GetInvitationByTokenAsync("token-123", Arg.Any<CancellationToken>())
            .Returns(invitation);

        ActionResult<InvitationResponse> result = await _controller.Verify("token-123", CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        InvitationResponse response = ok.Value.Should().BeOfType<InvitationResponse>().Subject;
        response.Id.Should().Be(invitation.Id.Value);
        response.Email.Should().Be("verify-fields@example.com");
        response.Status.Should().Be("Pending");
        response.ExpiresAt.Should().Be(invitation.ExpiresAt);
        response.CreatedAt.Should().Be(invitation.CreatedAt);
    }

    [Fact]
    public async Task Verify_WhenNotFound_AnswersNotFoundProblem()
    {
        _invitationService.GetInvitationByTokenAsync("invalid-token", Arg.Any<CancellationToken>())
            .Returns((Invitation?)null);

        ActionResult<InvitationResponse> result = await _controller.Verify("invalid-token", CancellationToken.None);

        ProblemResult problem = result.Result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(IdentityErrors.InvitationNotFound.Code);
    }

    [Fact]
    public async Task Verify_PassesToken_ToService()
    {
        _invitationService.GetInvitationByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((Invitation?)null);

        await _controller.Verify("specific-token", CancellationToken.None);

        await _invitationService.Received(1).GetInvitationByTokenAsync(
            "specific-token", Arg.Any<CancellationToken>());
    }
}
