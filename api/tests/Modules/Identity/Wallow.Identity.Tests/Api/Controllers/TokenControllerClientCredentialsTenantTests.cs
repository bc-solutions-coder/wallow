using System.Collections.Immutable;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Helpers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Identity;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Wallow.Identity.Tests.Api.Controllers;

/// <summary>
/// Checks that client-credentials organization claims come from application properties,
/// not from a tenant-looking client ID.
/// </summary>
public sealed class TokenControllerClientCredentialsTenantTests : IDisposable
{
    /// <summary>
    /// Application property used to store the tenant ID.
    /// </summary>
    private const string TenantPropertyName = ClientApplicationProperties.TenantId;

    /// <summary>
    /// Organization claim consumed by tenant resolution.
    /// </summary>
    private const string TenantClaimType = "org_id";

    private readonly UserManager<WallowUser> _userManager;
    private readonly IOpenIddictApplicationManager _applicationManager;
    private readonly TokenController _controller;
    private readonly IRegisteredClientRepository _clients = Substitute.For<IRegisteredClientRepository>();

    public TokenControllerClientCredentialsTenantTests()
    {
        IUserStore<WallowUser> userStore = Substitute.For<IUserStore<WallowUser>>();
        _userManager = Substitute.For<UserManager<WallowUser>>(
            userStore, null, null, null, null, null, null, null, null);

        _applicationManager = Substitute.For<IOpenIddictApplicationManager>();

        _controller = new TokenController(
            _userManager,
            _applicationManager,
            Substitute.For<IMembershipRepository>(),
            Substitute.For<IMembershipRoleResolver>(),
            _clients,
            NullLogger<TokenController>.Instance);
    }

    public void Dispose()
    {
        _controller.Dispose();
        _userManager.Dispose();
    }

    [Fact]
    public async Task Exchange_ClientCredentials_ShouldNotDeriveTheTenant_FromTheClientIdString()
    {
        ArrangeClientCredentials("sa-acme-worker");

        IActionResult result = await _controller.Exchange();

        ClaimsPrincipal principal = ResultPrincipal(result);

        principal.FindFirst(TenantClaimType).Should().BeNull(
            "the application record carries no tenant, so the token must carry no tenant claim. " +
            "Splitting the client id yields 'acme' — a value the person who named the service " +
            "account chose, which is an authorization input a caller must never control");
    }

    [Fact]
    public async Task Exchange_ClientCredentials_ShouldNotEmit_ATruncatedTenantId()
    {
        Guid tenantId = Guid.NewGuid();
        RegisteredClient registration = RegisteredClient.Create("sa-acme-worker", TenantId.Create(tenantId), ProductId.New(),
            "Machine", RegisteredClientKind.ServiceAccount, Guid.Empty, TimeProvider.System);
        _clients.GetByClientIdAsync("sa-acme-worker", Arg.Any<CancellationToken>()).Returns(registration);
        ArrangeClientCredentials($"sa-{tenantId.ToString("D", CultureInfo.InvariantCulture)}-worker");

        IActionResult result = await _controller.Exchange();

        Claim? tenantClaim = ResultPrincipal(result).FindFirst(TenantClaimType);

        if (tenantClaim is not null)
        {
            Guid.TryParse(tenantClaim.Value, out _).Should().BeTrue(
                "a tenant id is a Guid, and a Guid contains dashes — so splitting the client id " +
                "on '-' returns only the Guid's first block. '{0}' for client id 'sa-{1}-worker' " +
                "resolves to no tenant and matches no row",
                tenantClaim.Value,
                tenantId);
        }
    }

    [Fact]
    public async Task Exchange_ClientCredentials_ShouldEmit_TheTenantRecordedOnTheApplication()
    {
        Guid tenantId = Guid.NewGuid();
        RegisteredClient registration = RegisteredClient.Create("sa-acme-worker", TenantId.Create(tenantId), ProductId.New(),
            "Machine", RegisteredClientKind.ServiceAccount, Guid.Empty, TimeProvider.System);
        _clients.GetByClientIdAsync("sa-acme-worker", Arg.Any<CancellationToken>()).Returns(registration);
        ArrangeClientCredentials(
            "sa-acme-worker",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [TenantPropertyName] = JsonSerializer.SerializeToElement(
                    tenantId.ToString("D", CultureInfo.InvariantCulture))
            });

        IActionResult result = await _controller.Exchange();

        Claim? tenantClaim = ResultPrincipal(result).FindFirst(TenantClaimType);

        tenantClaim.Should().NotBeNull(
            "when the application record does declare a tenant, the token must carry it — that " +
            "record is the only trustworthy source, exactly as it already is for the operator flag");
        tenantClaim.Value.Should().Be(
            tenantId.ToString("D", CultureInfo.InvariantCulture),
            "the claim must be the tenant the application record names, whole and unparsed");
    }

    private void ArrangeClientCredentials(
        string clientId,
        IReadOnlyDictionary<string, JsonElement>? applicationProperties = null)
    {
        DefaultHttpContext httpContext = new();
        OpenIddictServerTransaction transaction = new()
        {
            Request = new OpenIddictRequest
            {
                GrantType = GrantTypes.ClientCredentials,
                ClientId = clientId
            }
        };
        httpContext.Features.Set(new OpenIddictServerAspNetCoreFeature { Transaction = transaction });

        object application = new();
        _applicationManager
            .FindByClientIdAsync(clientId, Arg.Any<CancellationToken>())
            .Returns(application);
        _applicationManager
            .GetPropertiesAsync(application, Arg.Any<CancellationToken>())
            .Returns(applicationProperties is null
                ? ImmutableDictionary<string, JsonElement>.Empty
                : applicationProperties.ToImmutableDictionary(StringComparer.Ordinal));

        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
    }

    private static ClaimsPrincipal ResultPrincipal(IActionResult result)
    {
        Microsoft.AspNetCore.Mvc.SignInResult signIn =
            result.Should().BeOfType<Microsoft.AspNetCore.Mvc.SignInResult>().Subject;
        return signIn.Principal;
    }
}
