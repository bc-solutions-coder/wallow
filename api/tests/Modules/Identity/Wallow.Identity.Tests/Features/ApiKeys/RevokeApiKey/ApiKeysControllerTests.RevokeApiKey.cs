using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class ApiKeysControllerTests
{
    [Fact]
    public async Task RevokeApiKey_WhenRevoked_ReturnsNoContent()
    {
        _apiKeyService.RevokeApiKeyAsync("key-1", _userId, Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.RevokeApiKey("key-1", CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task RevokeApiKey_WhenNotFound_ReturnsNotFound()
    {
        _apiKeyService.RevokeApiKeyAsync("nonexistent", _userId, Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.RevokeApiKey("nonexistent", CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(ApiKeysErrors.ApiKeyNotFound.Code);
    }

    [Fact]
    public async Task RevokeApiKey_WithNoUserClaim_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity())
            }
        };

        _currentUserService.GetCurrentUserId().Returns((Guid?)null);
        IActionResult result = await _controller.RevokeApiKey("key-1", CancellationToken.None);

        ObjectResult objectResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task RevokeApiKey_WithSubClaim_UsesSubClaimAsUserId()
    {
        Guid subUserId = Guid.NewGuid();
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("sub", subUserId.ToString())
                }, "TestAuth"))
            }
        };
        _currentUserService.GetCurrentUserId().Returns(subUserId);
        _apiKeyService.RevokeApiKeyAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(true);

        await _controller.RevokeApiKey("key-1", CancellationToken.None);

        await _apiKeyService.Received(1).RevokeApiKeyAsync("key-1", subUserId, Arg.Any<CancellationToken>());
    }
}
