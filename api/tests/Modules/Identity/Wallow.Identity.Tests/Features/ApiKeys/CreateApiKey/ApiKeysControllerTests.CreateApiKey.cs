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
    public async Task CreateApiKey_WithValidRequest_ReturnsCreated()
    {
        DateTimeOffset expiresAt = DateTimeOffset.UtcNow.AddDays(30);
        CreateApiKeyRequest request = new("Production Key", _storageReadScope, expiresAt);
        ApiKeyCreateResult createResult = new(true, "key-id-1", "fnd_full-api-key", "fnd_full", null);
        _apiKeyService.CreateApiKeyAsync(
            "Production Key", _userId, _tenantId,
            Arg.Any<IEnumerable<string>?>(), expiresAt, Arg.Any<CancellationToken>())
            .Returns(createResult);

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        CreatedAtActionResult created = result.Should().BeOfType<CreatedAtActionResult>().Subject;
        created.ActionName.Should().Be(nameof(ApiKeysController.ListApiKeys));
        ApiKeyCreatedResponse response = created.Value.Should().BeOfType<ApiKeyCreatedResponse>().Subject;
        response.KeyId.Should().Be("key-id-1");
        response.ApiKey.Should().Be("fnd_full-api-key");
        response.Prefix.Should().Be("fnd_full");
        response.Name.Should().Be("Production Key");
    }

    [Fact]
    public async Task CreateApiKey_WithEmptyName_ReturnsBadRequest()
    {
        CreateApiKeyRequest request = new("");

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        BadRequestObjectResult badRequest = result.Should().BeOfType<BadRequestObjectResult>().Subject;
        ValidationProblemDetails problem = badRequest.Value.Should().BeOfType<ValidationProblemDetails>().Subject;
        problem.Errors.Should().ContainKey("name")
            .WhoseValue.Should().ContainSingle().Which.Should().Be("API key name is required.");
    }

    [Fact]
    public async Task CreateApiKey_WithWhitespaceName_ReturnsBadRequest()
    {
        CreateApiKeyRequest request = new("   ");

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task CreateApiKey_WithNoUserClaim_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity())
            }
        };
        _currentUserService.GetCurrentUserId().Returns((Guid?)null);
        CreateApiKeyRequest request = new("Key");

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        ObjectResult objectResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task CreateApiKey_WithEmptyTenantId_ReturnsBadRequest()
    {
        _tenantContext.TenantId.Returns(new Shared.Kernel.Identity.TenantId(Guid.Empty));
        CreateApiKeyRequest request = new("Key");

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(ApiKeysErrors.OrganizationRequired.Code);
        problem.Detail.Should().Contain("organization");
    }

    [Fact]
    public async Task CreateApiKey_WhenServiceFails_Returns500WithoutTheStoreReason()
    {
        CreateApiKeyRequest request = new("Key");
        ApiKeyCreateResult createResult = new(false, null, null, null, "Duplicate key name");
        _apiKeyService.CreateApiKeyAsync(
            Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
            Arg.Any<IEnumerable<string>?>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(createResult);

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        problem.Code.Should().Be(ApiKeysErrors.CreateFailed.Code);
        problem.Detail.Should().NotContain("Duplicate key name");
    }

    [Fact]
    public async Task CreateApiKey_WithSubClaim_UsesSubClaimAsUserId()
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
        CreateApiKeyRequest request = new("Key");
        ApiKeyCreateResult createResult = new(true, "id", "key", "pfx", null);
        _apiKeyService.CreateApiKeyAsync(
            Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
            Arg.Any<IEnumerable<string>?>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(createResult);

        await _controller.CreateApiKey(request, CancellationToken.None);

        await _apiKeyService.Received(1).CreateApiKeyAsync(
            "Key", subUserId, _tenantId,
            Arg.Any<IEnumerable<string>?>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateApiKey_WithNonGuidUserClaim_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, "not-a-guid")
                }, "TestAuth"))
            }
        };
        _currentUserService.GetCurrentUserId().Returns((Guid?)null);
        CreateApiKeyRequest request = new("Key");

        IActionResult result = await _controller.CreateApiKey(request, CancellationToken.None);

        ObjectResult objectResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }
}
