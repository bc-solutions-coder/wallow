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
    public async Task Register_ValidatesReturnUrlAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupSuccessfulRegistration();

        await _controller.Register(new AccountRegisterRequest(
            TestEmail, TestPassword, TestPassword, ClientId, null, ClientAUrl));

        await _messageBus.Received(1).PublishAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            e.VerifyUrl.Contains($"returnUrl={Uri.EscapeDataString(ClientAUrl)}", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Register_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupSuccessfulRegistration();

        await _controller.Register(new AccountRegisterRequest(
            TestEmail, TestPassword, TestPassword, ClientId, null, ClientAUrl));

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
