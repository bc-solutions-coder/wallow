using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    [Fact]
    public async Task Login_WithNullUser_ReturnsUnauthorized()
    {
        _userManager.FindByEmailAsync("unknown@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.Login(new AccountLoginRequest("unknown@test.com", "password", false), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthInvalidCredentials.Code);
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsOkWithTicket()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IDataProtector innerProtector = Substitute.For<IDataProtector>();
        _dataProtectionProvider.CreateProtector("SignInTicket").Returns(innerProtector);
        innerProtector.CreateProtector("").Returns(innerProtector);

        // The time-limited wrapper delegates protection to this base protector.
        innerProtector.Protect(Arg.Any<byte[]>()).Returns(new byte[] { 1, 2, 3 });

        IActionResult result = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
    }

    [Fact]
    public async Task Login_WithLockedOutUser_Returns423()
    {
        WallowUser user = WallowUser.Create("Test", "User", "locked@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("locked@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);

        IActionResult result = await _controller.Login(new AccountLoginRequest("locked@test.com", "password", false), CancellationToken.None);

        ObjectResult statusResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(423);
    }

    [Fact]
    public async Task Login_WithNotAllowedUser_Returns403()
    {
        WallowUser user = WallowUser.Create("Test", "User", "unconfirmed@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("unconfirmed@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.NotAllowed);

        IActionResult result = await _controller.Login(new AccountLoginRequest("unconfirmed@test.com", "password", false), CancellationToken.None);

        ObjectResult statusResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "wrong", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        IActionResult result = await _controller.Login(new AccountLoginRequest("test@test.com", "wrong", false), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthInvalidCredentials.Code);
    }
}
