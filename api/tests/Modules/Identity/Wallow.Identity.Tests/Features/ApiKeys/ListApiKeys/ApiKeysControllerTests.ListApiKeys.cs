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
    public async Task ListApiKeys_ReturnsOkWithApiKeys()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<ApiKeyMetadata> keys =
        [
            new ApiKeyMetadata("key-1", "Prod Key", "fnd_prod", _userId, _tenantId,
                _storageReadScope, now, now.AddDays(30), now.AddHours(-1))
        ];
        _apiKeyService.ListApiKeysAsync(_userId, _tenantId, Arg.Any<CancellationToken>())
            .Returns(keys);

        IActionResult result = await _controller.ListApiKeys(CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        List<ApiKeyResponse> response = ok.Value.Should().BeOfType<List<ApiKeyResponse>>().Subject;
        response.Count.Should().Be(1);
        response[0].KeyId.Should().Be("key-1");
        response[0].Name.Should().Be("Prod Key");
        response[0].Prefix.Should().Be("fnd_prod");
    }

    [Fact]
    public async Task ListApiKeys_WithNoUserClaim_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity())
            }
        };

        _currentUserService.GetCurrentUserId().Returns((Guid?)null);
        IActionResult result = await _controller.ListApiKeys(CancellationToken.None);

        ObjectResult objectResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task ListApiKeys_MapsAllMetadataFields()
    {
        DateTimeOffset created = DateTimeOffset.UtcNow.AddDays(-7);
        DateTimeOffset expires = DateTimeOffset.UtcNow.AddDays(23);
        DateTimeOffset lastUsed = DateTimeOffset.UtcNow.AddHours(-2);
        List<ApiKeyMetadata> keys =
        [
            new ApiKeyMetadata("k1", "Key", "pfx", _userId, _tenantId,
                _twoScopes, created, expires, lastUsed)
        ];
        _apiKeyService.ListApiKeysAsync(_userId, _tenantId, Arg.Any<CancellationToken>()).Returns(keys);

        IActionResult result = await _controller.ListApiKeys(CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        List<ApiKeyResponse> response = ok.Value.Should().BeOfType<List<ApiKeyResponse>>().Subject;
        response[0].CreatedAt.Should().Be(created);
        response[0].ExpiresAt.Should().Be(expires);
        response[0].LastUsedAt.Should().Be(lastUsed);
        response[0].Scopes.Count.Should().Be(2);
    }
}
