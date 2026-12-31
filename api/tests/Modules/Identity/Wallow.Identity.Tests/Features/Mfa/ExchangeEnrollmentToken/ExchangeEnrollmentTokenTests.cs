using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class ExchangeEnrollmentTokenTests
{
    [Fact]
    public async Task ExchangeEnrollmentToken_AnonymousBrowserGetsOnlyThePartialCookie()
    {
        using MfaActions mfa = new();
        CancellationToken ct = TestContext.Current.CancellationToken;
        object? body = mfa.Controller.IssueEnrollmentToken().Should().BeOfType<OkObjectResult>().Which.Value;
        string token = JsonSerializer.SerializeToElement(body).GetProperty("token").GetString()!;
        mfa.Http.User = new ClaimsPrincipal();

        IActionResult result = await mfa.Controller.ExchangeEnrollmentToken(token, ct);

        object? response = result.Should().BeOfType<OkObjectResult>().Which.Value;
        JsonSerializer.SerializeToElement(response).GetProperty("succeeded").GetBoolean().Should().BeTrue();
        string cookie = mfa.Http.Response.Headers.SetCookie.Single()!;
        cookie.Should().StartWith("Identity.MfaPartial=").And.Contain("max-age=300")
            .And.Contain("secure").And.Contain("httponly").And.Contain("samesite=lax");
        mfa.Http.Request.Headers.Cookie = cookie.Split(';')[0];
        MfaPartialAuthPayload? payload = await mfa.PartialAuth.ValidatePartialCookieAsync(ct);
        payload.Should().NotBeNull();
        payload!.UserId.Should().Be(mfa.User.Id.ToString());
        payload.Email.Should().Be(mfa.User.Email);
        payload.AuthMethod.Should().Be("web_settings");
        payload.RememberMe.Should().BeFalse();
    }

    [Fact]
    public async Task ExchangeEnrollmentToken_ExpiredToken_RefusesWithoutSettingACookie()
    {
        using MfaActions mfa = new();
        string payload = JsonSerializer.Serialize(new EnrollmentTokenPayload(mfa.User.Id.ToString(), mfa.User.Email!));
        string expired = mfa.EnrollmentTokens.Protect(payload, DateTimeOffset.UtcNow.AddMinutes(-1));
        mfa.Http.User = new ClaimsPrincipal();

        IActionResult result = await mfa.Controller.ExchangeEnrollmentToken(expired, TestContext.Current.CancellationToken);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Which;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.MfaEnrollmentTokenInvalid.Code);
        mfa.Http.Response.Headers.SetCookie.Should().BeEmpty();
    }
}
