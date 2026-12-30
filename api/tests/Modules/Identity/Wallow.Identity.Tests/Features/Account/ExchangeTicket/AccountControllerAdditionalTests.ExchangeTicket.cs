using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task ExchangeTicket_WithValidTicketAndLocalReturnUrl_RedirectsToReturnUrl()
    {
        // Obtain a protected ticket through the login action.
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        IActionResult result = await _controller.ExchangeTicket(ticket, "/dashboard");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("/dashboard");
    }

    [Fact]
    public async Task ExchangeTicket_WithValidTicketAndNoReturnUrl_RedirectsToAuthUrl()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", true), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        IActionResult result = await _controller.ExchangeTicket(ticket, null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002");
    }

    [Fact]
    public async Task ExchangeTicket_WithValidTicketButUserNotFound_AnswersTicketInvalid()
    {
        WallowUser loginUser = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(loginUser);
        _signInManager.CheckPasswordSignInAsync(loginUser, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        // Simulate deletion between ticket issuance and exchange.
        _userManager.FindByEmailAsync("test@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ExchangeTicket(ticket, null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }

    [Fact]
    public async Task ExchangeTicket_WithNonLocalReturnUrl_RedirectsToAuthUrl()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        IActionResult result = await _controller.ExchangeTicket(ticket, "http://evil.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002");
    }

    [Fact]
    public async Task ExchangeTicket_WithFormatException_AnswersTicketInvalid()
    {
        IActionResult result = await _controller.ExchangeTicket("not-base64-!@#$", null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }

    [Fact]
    public async Task ExchangeTicket_WithEmptyTicket_AnswersTicketInvalid()
    {
        IActionResult result = await _controller.ExchangeTicket("", null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }
}
