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
    public async Task ValidateRedirectUri_ValidatesAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        IActionResult result = await _controller.ValidateRedirectUri(ClientAUrl, ClientId, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("true");
    }

    [Fact]
    public async Task ValidateRedirectUri_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        await _controller.ValidateRedirectUri(ClientAUrl, ClientId, CancellationToken.None);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
