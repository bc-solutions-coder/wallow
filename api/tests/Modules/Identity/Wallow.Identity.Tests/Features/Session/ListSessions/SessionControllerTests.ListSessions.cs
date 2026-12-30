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
    public async Task ListSessions_ReturnsActiveSessionsForCurrentUser()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<ActiveSession> sessions =
        [
            CreateSession(Guid.NewGuid(), now, now, now.AddHours(24)),
            CreateSession(Guid.NewGuid(), now.AddMinutes(-30), now.AddMinutes(-5), now.AddHours(23))
        ];

        _sessionService.GetActiveSessionsAsync(
                Guid.Parse(TestUserId), Arg.Any<CancellationToken>())
            .Returns(sessions);

        IActionResult result = await _controller.ListSessions(CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        List<SessionDto> dtos = ok.Value.Should().BeOfType<List<SessionDto>>().Subject;
        dtos.Should().HaveCount(2);
        dtos[0].Id.Should().Be(sessions[0].Id.Value);
        dtos[0].CreatedAt.Should().Be(sessions[0].CreatedAt);
        dtos[0].LastActivityAt.Should().Be(sessions[0].LastActivityAt);
        dtos[0].ExpiresAt.Should().Be(sessions[0].ExpiresAt);
    }

    [Fact]
    public async Task ListSessions_SessionDto_DoesNotContainSessionToken()
    {
        // Session listings must not expose the bearer session token.
        System.Reflection.PropertyInfo[] properties = typeof(SessionDto).GetProperties();
        string[] propertyNames = properties.Select(p => p.Name).ToArray();

        propertyNames.Should().NotContain("SessionToken");
        propertyNames.Should().BeEquivalentTo(["Id", "CreatedAt", "LastActivityAt", "ExpiresAt"]);
    }
}
