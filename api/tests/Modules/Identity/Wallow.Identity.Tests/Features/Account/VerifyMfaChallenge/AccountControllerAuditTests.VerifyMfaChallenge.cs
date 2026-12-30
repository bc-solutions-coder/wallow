using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;
using AccountLoginRequest = Wallow.Identity.Api.Contracts.Requests.AccountLoginRequest;
using MfaVerifyRequest = Wallow.Identity.Api.Contracts.Requests.MfaVerifyRequest;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAuditTests
{
    [Fact]
    public async Task VerifyMfaChallenge_OnSuccess_PublishesUserLoginSucceededEvent()
    {
        string userId = Guid.NewGuid().ToString();
        MfaPartialAuthPayload payload = new(userId, TestEmail, "password", false, DateTimeOffset.UtcNow);
        _mfaPartialAuthService.ValidatePartialCookieAsync(Arg.Any<CancellationToken>()).Returns(payload);

        WallowUser user = WallowUser.Create("Test", "User", TestEmail, TimeProvider.System);
        typeof(WallowUser).GetProperty("TotpSecretEncrypted")!.SetValue(user, "encrypted-secret");
        _signInManager.UserManager.FindByIdAsync(userId).Returns(user);

        _mfaService.ValidateTotpAsync("encrypted-secret", "123456", Arg.Any<CancellationToken>()).Returns(true);

        await _controller.VerifyMfaChallenge(new MfaVerifyRequest("123456"), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserLoginSucceededEvent>(e =>
            e.UserId == user.Id &&
            e.TenantId == null &&
            e.IpAddress == TestIpAddress));
    }

    [Fact]
    public async Task VerifyMfaChallenge_OnInvalidCode_PublishesUserLoginFailedEvent()
    {
        string userId = Guid.NewGuid().ToString();
        MfaPartialAuthPayload payload = new(userId, TestEmail, "password", false, DateTimeOffset.UtcNow);
        _mfaPartialAuthService.ValidatePartialCookieAsync(Arg.Any<CancellationToken>()).Returns(payload);

        WallowUser user = WallowUser.Create("Test", "User", TestEmail, TimeProvider.System);
        typeof(WallowUser).GetProperty("TotpSecretEncrypted")!.SetValue(user, "encrypted-secret");
        _signInManager.UserManager.FindByIdAsync(userId).Returns(user);

        _mfaService.ValidateTotpAsync("encrypted-secret", "wrong", Arg.Any<CancellationToken>()).Returns(false);
        _mfaService.ValidateBackupCodeAsync(userId, "wrong", Arg.Any<CancellationToken>()).Returns(false);
        _mfaLockoutService.RecordFailureAsync(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new MfaLockoutResult(false, 0, 0, null));

        await _controller.VerifyMfaChallenge(new MfaVerifyRequest("wrong"), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserLoginFailedEvent>(e =>
            e.UserId == user.Id &&
            e.Reason == "invalid_mfa_code" &&
            e.IpAddress == TestIpAddress));
    }
}
