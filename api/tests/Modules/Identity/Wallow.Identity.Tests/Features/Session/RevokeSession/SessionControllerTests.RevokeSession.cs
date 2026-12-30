using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;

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
