using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wolverine;
using AccountLoginRequest = Wallow.Identity.Api.Contracts.Requests.AccountLoginRequest;
using MfaVerifyRequest = Wallow.Identity.Api.Contracts.Requests.MfaVerifyRequest;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerLoginTests
{
    [Fact]
    public async Task VerifyMfaChallenge_WhenPartialCookieAbsent_Returns401()
    {
        _mfaPartialAuthService.ValidatePartialCookieAsync(Arg.Any<CancellationToken>())
            .Returns((MfaPartialAuthPayload?)null);

        IActionResult result = await _controller.VerifyMfaChallenge(
            new MfaVerifyRequest("123456"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.MfaSessionMissing.Code);
    }

    [Fact]
    public async Task VerifyMfaChallenge_WithValidTotp_UpgradesToFullAuthAndReturnsSuccess()
    {
        string userId = Guid.NewGuid().ToString();
        MfaPartialAuthPayload payload = new(userId, TestEmail, "password", false, DateTimeOffset.UtcNow);
        _mfaPartialAuthService.ValidatePartialCookieAsync(Arg.Any<CancellationToken>())
            .Returns(payload);

        WallowUser user = WallowUser.Create("Test", "User", TestEmail, TimeProvider.System);
        typeof(WallowUser).GetProperty("TotpSecretEncrypted")!.SetValue(user, "encrypted-secret");
        _signInManager.UserManager.FindByIdAsync(userId).Returns(user);

        _mfaService.ValidateTotpAsync("encrypted-secret", "123456", Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.VerifyMfaChallenge(
            new MfaVerifyRequest("123456"), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"succeeded\":true");

        await _mfaPartialAuthService.Received(1).UpgradeToFullAuthAsync(
            userId, false, Arg.Any<CancellationToken>());
    }
}
