using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginClientIdFlowTests
{
    [Fact]
    public async Task ExternalLoginCallback_RecoversClientIdStashedByTheChallenge()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupLinkedAccount(stashedClientId: ClientId);

        // Model a callback that receives its client ID only from challenge properties.
        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, clientId: null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be(ClientAUrl);
    }

    [Fact]
    public async Task ExternalLoginCallback_PassesTheStashedClientIdToTheRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupLinkedAccount(stashedClientId: ClientId);

        await _controller.ExternalLoginCallback(ClientAUrl, clientId: null);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// An explicit client ID must still reach redirect validation.
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_WithExplicitClientId_StillValidatesAgainstIt()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupLinkedAccount(stashedClientId: null);

        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, ClientId);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be(ClientAUrl);
    }

    [Fact]
    public async Task ExternalLoginCallback_NewUser_AcceptTermsRedirectCarriesClientId()
    {
        AllowEveryReturnUrl();
        SetupUnknownAccount(stashedClientId: ClientId);

        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, clientId: null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("/accept-terms?");
        redirect.Url.Should().Contain(ClientIdQueryParam);
    }

    /// <summary>
    /// Omit client_id from the accept-terms redirect when no client ID was supplied.
    /// </summary>
    [Fact]
    public async Task ExternalLoginCallback_NewUserWithoutClientId_AcceptTermsRedirectCarriesNone()
    {
        AllowEveryReturnUrl();
        SetupUnknownAccount(stashedClientId: null);

        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, clientId: null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("/accept-terms?");
        redirect.Url.Should().NotContain(ClientIdItemKey);
    }

    [Fact]
    public async Task ExternalLoginCallback_UserWithMfaEnabled_MfaChallengeRedirectCarriesClientId()
    {
        AllowEveryReturnUrl();
        SetupLinkedAccount(stashedClientId: ClientId, mfaEnabled: true);

        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, clientId: null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("/mfa/challenge?");
        redirect.Url.Should().Contain(ClientIdQueryParam);
    }

    [Fact]
    public async Task ExternalLoginCallback_OrgRequiresMfaOutsideGrace_MfaChallengeRedirectCarriesClientId()
    {
        AllowEveryReturnUrl();
        SetupLinkedAccount(stashedClientId: ClientId, mfaEnabled: false, orgRequiresMfa: true);

        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, clientId: null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("/mfa/challenge?");
        redirect.Url.Should().Contain(ClientIdQueryParam);
    }
}
