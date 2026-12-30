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
    private readonly ISessionService _sessionService = Substitute.For<ISessionService>();
    private readonly SessionController _controller;
    private const string TestUserId = "550e8400-e29b-41d4-a716-446655440000";

    public SessionControllerTests()
    {
        _controller = new SessionController(_sessionService);

        ClaimsIdentity identity = new(
            [new Claim(ClaimTypes.NameIdentifier, TestUserId)],
            "TestAuth");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity)
            }
        };
    }

    private static ActiveSession CreateSession(
        Guid id, DateTimeOffset createdAt, DateTimeOffset lastActivityAt, DateTimeOffset expiresAt)
    {
        ActiveSession session = (ActiveSession)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(ActiveSession));

        typeof(ActiveSession).GetProperty("Id")!
            .SetValue(session, ActiveSessionId.Create(id));
        typeof(ActiveSession).GetProperty("CreatedAt")!
            .SetValue(session, createdAt);
        typeof(ActiveSession).GetProperty("LastActivityAt")!
            .SetValue(session, lastActivityAt);
        typeof(ActiveSession).GetProperty("ExpiresAt")!
            .SetValue(session, expiresAt);
        typeof(ActiveSession).GetProperty("SessionToken")!
            .SetValue(session, "should-not-be-exposed");

        return session;
    }
}
