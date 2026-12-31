using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class SessionControllerTests
{
    [Fact]
    public async Task RevokeSession_ReturnsNoContent()
    {
        Guid sessionId = Guid.NewGuid();

        IActionResult result = await _controller.RevokeSession(sessionId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _sessionService.Received(1)
            .RevokeSessionAsync(sessionId, Guid.Parse(TestUserId), Arg.Any<CancellationToken>());
    }
}
