using Microsoft.AspNetCore.Mvc;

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
