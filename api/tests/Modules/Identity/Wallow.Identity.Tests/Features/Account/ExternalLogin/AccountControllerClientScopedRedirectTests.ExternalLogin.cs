using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task ExternalLogin_ValidatesReturnUrlAgainstRequestClientId()
    {
        SetupRegisteredProvider();
        AllowOnlyForClient(ClientAUrl, ClientId);

        IActionResult result = await _controller.ExternalLogin("Google", ClientAUrl, ClientId);

        result.Should().BeOfType<ChallengeResult>();
    }

    [Fact]
    public async Task ExternalLogin_PassesRequestClientIdToRedirectValidator()
    {
        SetupRegisteredProvider();
        AllowOnlyForClient(ClientAUrl, ClientId);

        await _controller.ExternalLogin("Google", ClientAUrl, ClientId);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
