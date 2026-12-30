using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class InvitationsControllerTests
{
    [Fact]
    public async Task Revoke_ReturnsNoContent()
    {
        Guid id = Guid.NewGuid();

        ActionResult result = await _controller.Revoke(id, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _invitationService.Received(1).RevokeInvitationAsync(id, _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Revoke_PassesCorrectUserId_ToService()
    {
        Guid invitationId = Guid.NewGuid();

        await _controller.Revoke(invitationId, CancellationToken.None);

        await _invitationService.Received(1).RevokeInvitationAsync(
            invitationId, _userId, Arg.Any<CancellationToken>());
    }
}
