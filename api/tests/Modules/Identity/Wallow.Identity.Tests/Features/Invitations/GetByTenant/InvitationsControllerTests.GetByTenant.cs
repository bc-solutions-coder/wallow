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
    public async Task GetByTenant_ReturnsOk_WithInvitationList()
    {
        List<Invitation> invitations =
        [
            CreateTestInvitation("a@test.com"),
            CreateTestInvitation("b@test.com")
        ];
        _invitationRepository.GetPagedByTenantAsync(_tenantId.Value, 0, 20, Arg.Any<CancellationToken>())
            .Returns(invitations);

        ActionResult<List<InvitationResponse>> result = await _controller.GetByTenant(0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<InvitationResponse> responses = ok.Value.Should().BeOfType<List<InvitationResponse>>().Subject;
        responses.Count.Should().Be(2);
    }

    [Fact]
    public async Task GetByTenant_WhenEmpty_ReturnsOk_WithEmptyList()
    {
        _invitationRepository.GetPagedByTenantAsync(_tenantId.Value, 0, 20, Arg.Any<CancellationToken>())
            .Returns(new List<Invitation>());

        ActionResult<List<InvitationResponse>> result = await _controller.GetByTenant(0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<InvitationResponse> responses = ok.Value.Should().BeOfType<List<InvitationResponse>>().Subject;
        responses.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByTenant_PassesSkipAndTake_ToRepository()
    {
        _invitationRepository.GetPagedByTenantAsync(_tenantId.Value, 10, 5, Arg.Any<CancellationToken>())
            .Returns(new List<Invitation>());

        await _controller.GetByTenant(10, 5, CancellationToken.None);

        await _invitationRepository.Received(1).GetPagedByTenantAsync(
            _tenantId.Value, 10, 5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetByTenant_MapsResponseFields_ForEachInvitation()
    {
        Invitation invitation = CreateTestInvitation("fields@test.com");
        _invitationRepository.GetPagedByTenantAsync(_tenantId.Value, 0, 20, Arg.Any<CancellationToken>())
            .Returns(new List<Invitation> { invitation });

        ActionResult<List<InvitationResponse>> result = await _controller.GetByTenant(0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<InvitationResponse> responses = ok.Value.Should().BeOfType<List<InvitationResponse>>().Subject;
        InvitationResponse response = responses.Single();
        response.Id.Should().Be(invitation.Id.Value);
        response.Email.Should().Be("fields@test.com");
        response.Status.Should().Be("Pending");
        response.ExpiresAt.Should().Be(invitation.ExpiresAt);
        response.CreatedAt.Should().Be(invitation.CreatedAt);
        response.AcceptedByUserId.Should().BeNull();
    }
}
