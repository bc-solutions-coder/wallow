using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Infrastructure.Authorization;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Identity.Tests.Infrastructure;

public sealed class ApiKeyAuthenticationMiddlewareTests
{
    private const string Key = "sk_live_example";
    private readonly IApiKeyService _validator = Substitute.For<IApiKeyService>();
    private readonly DefaultHttpContext _context = new();
    private readonly TenantContext _tenant = new();
    private int _nextCalls;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingOrBlankHeader_PreservesPrincipalAndSkipsValidation(string? header)
    {
        ClaimsPrincipal original = _context.User;

        await InvokeAsync(header);

        _nextCalls.Should().Be(1);
        _context.User.Should().BeSameAs(original);
        _tenant.IsResolved.Should().BeFalse();
        await _validator.DidNotReceive().ValidateApiKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Invalid API key")]
    [InlineData("Key revoked")]
    [InlineData("API key expired")]
    [InlineData(null)]
    public async Task InvalidKey_StopsPipelineWithCatalogProblem(string? reason)
    {
        await using ServiceProvider problems = (ServiceProvider)ProblemTestServices.Build();
        _context.RequestServices = problems;
        await using MemoryStream response = new();
        _context.Response.Body = response;
        _validator.ValidateApiKeyAsync(Key, Arg.Any<CancellationToken>())
            .Returns(new ApiKeyValidationResult(false, null, null, null, null, reason));

        await InvokeAsync(Key);

        _nextCalls.Should().Be(0);
        _tenant.IsResolved.Should().BeFalse();
        _context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        _context.Response.ContentType.Should().StartWith("application/problem+json");
        response.Position = 0;
        JsonElement body = await JsonSerializer.DeserializeAsync<JsonElement>(
            response, cancellationToken: TestContext.Current.CancellationToken);
        body.GetProperty("status").GetInt32().Should().Be(StatusCodes.Status401Unauthorized);
        body.GetProperty("code").GetString().Should().Be(ApiKeysErrors.ApiKeyInvalid.Code);
        body.GetProperty("detail").GetString().Should().Be(ApiKeysErrors.ApiKeyInvalid.DefaultMessage);
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
        body.GetProperty("type").GetString().Should().Be("about:blank");
    }

    [Fact]
    public async Task ValidKey_AuthenticatesTheOwnerAndResolvesTheOrganization()
    {
        ApiKeyValidationResult result = AcceptKey();

        await InvokeAsync(Key);

        _nextCalls.Should().Be(1);
        _context.User.Identity!.IsAuthenticated.Should().BeTrue();
        _context.User.FindFirst(ClaimTypes.NameIdentifier)!.Value.Should().Be(result.UserId.ToString());
        _context.User.FindFirst("sub")!.Value.Should().Be(result.UserId.ToString());
        _context.User.FindFirst("api_key_id")!.Value.Should().Be(result.KeyId);
        _context.User.GetAuthMethod().Should().Be("api_key");
        _context.User.GetTenantId().Should().Be(result.TenantId.ToString());
        _tenant.IsResolved.Should().BeTrue();
        _tenant.TenantId.Value.Should().Be(result.TenantId!.Value);
        _tenant.TenantName.Should().Be($"api-key-{result.KeyId}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("inquiries.read")]
    [InlineData("inquiries.read users.read")]
    public async Task ValidKey_UsesOnlyTheKeysOwnScopes(string? grantedScopes)
    {
        string[]? scopes = grantedScopes?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        AcceptKey(scopes);

        await InvokeAsync(Key);

        _nextCalls.Should().Be(1);
        _context.User.Identity!.IsAuthenticated.Should().BeTrue();
        _context.User.FindAll("scope").Select(claim => claim.Value).Should().Equal(scopes ?? []);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MixedCredentials_StopBeforeKeyValidation(bool authenticated)
    {
        await using ServiceProvider problems = (ServiceProvider)ProblemTestServices.Build();
        _context.RequestServices = problems;
        await using MemoryStream response = new();
        _context.Response.Body = response;
        if (authenticated)
        {
            _context.User = new ClaimsPrincipal(new ClaimsIdentity("Cookie"));
        }
        else
        {
            _context.Request.Headers.Authorization = "Bearer invalid";
        }

        await InvokeAsync(Key);

        _nextCalls.Should().Be(0);
        _tenant.IsResolved.Should().BeFalse();
        _context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        await _validator.DidNotReceive().ValidateApiKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Validation_ForwardsTheRequestCancellationToken()
    {
        AcceptKey();
        _context.RequestAborted = TestContext.Current.CancellationToken;

        await InvokeAsync(Key);

        await _validator.Received(1).ValidateApiKeyAsync(Key, _context.RequestAborted);
    }

    private ApiKeyValidationResult AcceptKey(IReadOnlyList<string>? scopes = null)
    {
        ApiKeyValidationResult result = new(true, "key-id", Guid.NewGuid(), Guid.NewGuid(), scopes, null);
        _validator.ValidateApiKeyAsync(Key, Arg.Any<CancellationToken>()).Returns(result);
        return result;
    }

    private async Task InvokeAsync(string? header)
    {
        if (header is not null)
        {
            _context.Request.Headers["X-Api-Key"] = header;
        }

        await using ServiceProvider services = new ServiceCollection()
            .AddScoped(_ => _validator)
            .BuildServiceProvider(validateScopes: true);
        ApiKeyAuthenticationMiddleware middleware = new(_ =>
        {
            _nextCalls++;
            return Task.CompletedTask;
        }, NullLogger<ApiKeyAuthenticationMiddleware>.Instance);

        await middleware.InvokeAsync(_context, services.GetRequiredService<IServiceScopeFactory>(), _tenant);
    }
}
