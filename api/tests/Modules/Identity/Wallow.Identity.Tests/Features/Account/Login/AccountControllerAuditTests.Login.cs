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
    public async Task Login_OnSuccess_PublishesUserLoginSucceededEvent()
    {
        WallowUser user = CreateTestUser();
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(false, false));

        await _controller.Login(new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserLoginSucceededEvent>(e =>
            e.UserId == user.Id &&
            e.TenantId == null &&
            e.IpAddress == TestIpAddress));
    }

    [Fact]
    public async Task Login_OnSuccessWithMfaRequired_DoesNotPublishSucceededEvent()
    {
        WallowUser user = CreateTestUser();
        typeof(WallowUser).GetProperty(nameof(WallowUser.MfaEnabled))!.SetValue(user, true);
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>()).Returns(false);

        await _controller.Login(new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<UserLoginSucceededEvent>());
    }

    [Fact]
    public async Task Login_OnInvalidCredentials_PublishesUserLoginFailedEvent()
    {
        WallowUser user = CreateTestUser();
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        await _controller.Login(new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserLoginFailedEvent>(e =>
            e.UserId == user.Id &&
            e.TenantId == null &&
            e.IpAddress == TestIpAddress &&
            e.Reason == "invalid_credentials"));
    }

    [Fact]
    public async Task Login_OnAccountNotFound_PublishesUserLoginFailedEvent()
    {
        _userManager.FindByEmailAsync(TestEmail).Returns((WallowUser?)null);

        await _controller.Login(new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserLoginFailedEvent>(e =>
            e.Reason == "account_not_found" &&
            e.IpAddress == TestIpAddress));
    }

    [Fact]
    public async Task Login_OnLockedOut_PublishesUserAccountLockedOutEvent()
    {
        WallowUser user = CreateTestUser();
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);

        await _controller.Login(new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserAccountLockedOutEvent>(e =>
            e.UserId == user.Id &&
            e.TenantId == null &&
            e.IpAddress == TestIpAddress));
    }
}
