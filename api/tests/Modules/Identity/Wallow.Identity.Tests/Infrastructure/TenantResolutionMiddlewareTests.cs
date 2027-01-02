using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Infrastructure.Authorization;
using Wallow.Identity.Infrastructure.MultiTenancy;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Identity.Tests.Infrastructure;

public class TenantResolutionMiddlewareTests
{
    private readonly ILogger<TenantResolutionMiddleware> _logger = Substitute.For<ILogger<TenantResolutionMiddleware>>();
    private bool _nextCalled;

    [Fact]
    public async Task InvokeAsync_UnauthenticatedUser_CallsNextWithoutResolvingTenant()
    {
        TenantContext tenantContext = new TenantContext();
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = new DefaultHttpContext();

        await middleware.InvokeAsync(context, tenantContext);

        _nextCalled.Should().BeTrue();
        tenantContext.IsResolved.Should().BeFalse();
    }

    [Theory]
    [InlineData("is_global_admin")]
    [InlineData("is_operator")]
    [InlineData("unprivileged")]
    public async Task TenantHintsCannotReplaceAVerifiedOwner(string claim)
    {
        Guid tenantId = Guid.NewGuid();
        TenantContext tenant = new();
        tenant.SetTenant(new Wallow.Shared.Kernel.Identity.TenantId(tenantId));
        DefaultHttpContext context = CreateAuthenticatedContext(new Claim("org_id", tenantId.ToString()), new Claim(claim, "true"));
        context.Request.Headers["X-Tenant-Id"] = Guid.NewGuid().ToString();

        await CreateMiddleware().InvokeAsync(context, tenant);

        _nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        tenant.TenantId.Value.Should().Be(tenantId);
    }

    [Fact]
    public async Task VerifiedOwnerAndPrimaryRegionAreUnaffectedByRequestHints()
    {
        Guid tenantId = Guid.NewGuid();
        TenantContext tenant = new();
        tenant.SetTenant(new Wallow.Shared.Kernel.Identity.TenantId(tenantId));
        DefaultHttpContext context = CreateAuthenticatedContext(new Claim("org_id", tenantId.ToString()));
        context.Request.Headers["X-Tenant-Id"] = tenantId.ToString();
        context.Request.Headers["X-Tenant-Region"] = "elsewhere";

        await CreateMiddleware().InvokeAsync(context, tenant);

        _nextCalled.Should().BeTrue();
        context.Items["TenantId"].Should().Be(tenantId.ToString());
        tenant.Region.Should().Be(RegionConfiguration.PrimaryRegion);
    }

    [Theory]
    [InlineData("management", "wallow-management", true, true)]
    [InlineData("management", "wallow-api", true, false)]
    [InlineData("management", "wallow-management", false, false)]
    [InlineData("customer", "wallow-management", true, false)]
    [InlineData("customer", "wallow-api", true, false)]
    public async Task ManagementSessionsAreLimitedToTheirOwnAudience(
        string clientId, string audience, bool managementEndpoint, bool allowed)
    {
        DefaultHttpContext context = CreateAuthenticatedContext(new Claim("aud", audience), new Claim("client_id", clientId));
        context.SetEndpoint(managementEndpoint ? EndpointWith(new ManagementOnlyAttribute()) : EndpointWith(new AllowAnonymousAttribute()));
        await CreateMiddleware().InvokeAsync(context, new TenantContext());

        _nextCalled.Should().Be(allowed);
        context.Response.StatusCode.Should().Be(allowed ? StatusCodes.Status200OK : StatusCodes.Status403Forbidden);
    }

    [Theory]
    [InlineData("app-customer", "is_operator", "false")]
    [InlineData("sa-billing", "is_operator", "true")]
    [InlineData("sa-billing", "is_operator", "false")]
    [InlineData("operator", "is_operator", "true")]
    [InlineData("sa-billing", "is_global_admin", "true")]
    [InlineData("management", "is_global_admin", "false")]
    public async Task NeitherRoleNorClientNameCanChangeTheOwner(string client, string claim, string value)
    {
        Guid id = Guid.NewGuid();
        DefaultHttpContext context = CreateAuthenticatedContext(
            new Claim("azp", client), new Claim(claim, value), new Claim(ClaimTypes.Role, "admin"),
            new Claim("org_id", id.ToString()));
        TenantContext owner = new();
        owner.SetTenant(new Wallow.Shared.Kernel.Identity.TenantId(id));
        context.Request.Headers["X-Tenant-Id"] = Guid.NewGuid().ToString();

        await CreateMiddleware().InvokeAsync(context, owner);

        _nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        owner.TenantId.Value.Should().Be(id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    public async Task InvalidHintsDoNotSelectATenant(string hint)
    {
        DefaultHttpContext context = CreateAuthenticatedContext(new Claim(ClaimTypes.Role, "admin"));
        context.Request.Headers["X-Tenant-Id"] = hint;
        await CreateMiddleware().InvokeAsync(context, new TenantContext());
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        _nextCalled.Should().BeFalse();
    }

    [Fact]
    public async Task VerifiedUserIsTaggedOnTheCurrentActivity()
    {
        using var activity = new System.Diagnostics.Activity("test").Start();
        string id = Guid.NewGuid().ToString();
        DefaultHttpContext context = CreateAuthenticatedContext(new Claim(ClaimTypes.NameIdentifier, id));
        await CreateMiddleware().InvokeAsync(context, new TenantContext());
        activity.GetTagItem("enduser.id").Should().Be(id);
    }

    #region Organization-less callers

    [Fact]
    public async Task InvokeAsync_TokenWithoutOrganization_OnATenantScopedEndpoint_IsForbidden()
    {
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = CreateAuthenticatedContext();
        context.SetEndpoint(EndpointWith(new AuthorizeAttribute()));

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        context.Response.ContentType.Should().StartWith("application/problem+json");

        context.Response.Body.Position = 0;
        JsonElement body = await JsonSerializer.DeserializeAsync<JsonElement>(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        body.GetProperty("code").GetString().Should().Be(SharedErrors.Forbidden.Code);
        body.GetProperty("detail").GetString().Should().Contain("organization");
        body.GetProperty("traceId").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task InvokeAsync_TokenWithoutOrganization_OnAnEndpointAllowedWithoutOne_CallsNext()
    {
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = CreateAuthenticatedContext();
        context.SetEndpoint(EndpointWith(new AuthorizeAttribute(), new AllowWithoutOrganizationAttribute()));

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task InvokeAsync_TokenWithoutOrganization_OnAnAnonymousEndpoint_CallsNext()
    {
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = CreateAuthenticatedContext();
        context.SetEndpoint(EndpointWith(new AllowAnonymousAttribute()));

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeTrue();
    }

    [Fact]
    public async Task InvokeAsync_TokenWithoutOrganization_WhenNoEndpointMatched_CallsNext()
    {
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = CreateAuthenticatedContext();

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeTrue();
    }

    [Fact]
    public async Task UnverifiedOrganizationClaimDoesNotGrantAccess()
    {
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = CreateAuthenticatedContext(new Claim("org_id", Guid.NewGuid().ToString()));
        context.SetEndpoint(EndpointWith(new AuthorizeAttribute()));

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task GlobalAdminWithoutAnOrganizationCannotSelectDataWithAHeader()
    {
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = CreateAuthenticatedContext(
            new Claim(ClaimsPrincipalExtensions.GlobalAdminClaimType, "true"));
        context.Request.Headers["X-Tenant-Id"] = Guid.NewGuid().ToString();
        context.SetEndpoint(EndpointWith(new AuthorizeAttribute()));

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task InvokeAsync_AuthHostCookieSession_WithoutAnOrganization_CallsNext()
    {
        // The auth cookie can reach sign-in endpoints without a selected organization.
        TenantResolutionMiddleware middleware = CreateMiddleware();
        DefaultHttpContext context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())],
                IdentityConstants.ApplicationScheme)),
        };
        context.SetEndpoint(EndpointWith(new AuthorizeAttribute()));

        await middleware.InvokeAsync(context, new TenantContext());

        _nextCalled.Should().BeTrue();
    }

    private static Endpoint EndpointWith(params object[] metadata) =>
        new(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test");

    #endregion

    private TenantResolutionMiddleware CreateMiddleware()
    {
        _nextCalled = false;
        return new TenantResolutionMiddleware(
            _ =>
            {
                _nextCalled = true;
                return Task.CompletedTask;
            },
            _logger);
    }

    private static DefaultHttpContext CreateAuthenticatedContext(params Claim[] claims)
    {
        DefaultHttpContext context = new DefaultHttpContext { RequestServices = ProblemTestServices.Build() };
        context.Response.Body = new MemoryStream();
        ClaimsIdentity identity = new(claims, "test");
        context.User = new ClaimsPrincipal(identity);
        return context;
    }
}
