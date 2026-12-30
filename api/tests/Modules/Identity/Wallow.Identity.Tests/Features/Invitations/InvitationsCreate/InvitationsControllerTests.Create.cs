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
    public async Task Create_ReturnsCreatedAtAction_WithInvitationResponse()
    {
        Invitation invitation = CreateTestInvitation();
        _invitationService.CreateInvitationAsync("test@example.com", _userId, Arg.Any<CancellationToken>())
            .Returns(invitation);

        CreateInvitationRequest request = new("test@example.com");

        ActionResult<InvitationResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        created.ActionName.Should().Be(nameof(InvitationsController.Verify));
        InvitationResponse response = created.Value.Should().BeOfType<InvitationResponse>().Subject;
        response.Email.Should().Be("test@example.com");
    }

    [Fact]
    public async Task Create_MapsAllResponseFields_Correctly()
    {
        Invitation invitation = CreateTestInvitation("mapped@example.com");
        _invitationService.CreateInvitationAsync("mapped@example.com", _userId, Arg.Any<CancellationToken>())
            .Returns(invitation);

        CreateInvitationRequest request = new("mapped@example.com");

        ActionResult<InvitationResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        InvitationResponse response = created.Value.Should().BeOfType<InvitationResponse>().Subject;
        response.Id.Should().Be(invitation.Id.Value);
        response.Email.Should().Be("mapped@example.com");
        response.Status.Should().Be("Pending");
        response.ExpiresAt.Should().Be(invitation.ExpiresAt);
        response.CreatedAt.Should().Be(invitation.CreatedAt);
        response.AcceptedByUserId.Should().BeNull();
    }

    [Fact]
    public async Task Create_RouteValues_ContainToken()
    {
        Invitation invitation = CreateTestInvitation();
        _invitationService.CreateInvitationAsync("test@example.com", _userId, Arg.Any<CancellationToken>())
            .Returns(invitation);

        CreateInvitationRequest request = new("test@example.com");

        ActionResult<InvitationResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        created.RouteValues.Should().ContainKey("token");
        created.RouteValues!["token"].Should().Be(invitation.Token);
    }

    [Fact]
    public async Task Create_PassesCorrectArguments_ToService()
    {
        Invitation invitation = CreateTestInvitation("verify@example.com");
        _invitationService.CreateInvitationAsync(
                Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(invitation);

        CreateInvitationRequest request = new("verify@example.com");

        await _controller.Create(request, CancellationToken.None);

        await _invitationService.Received(1).CreateInvitationAsync(
            "verify@example.com", _userId, Arg.Any<CancellationToken>());
    }
}
