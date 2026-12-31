using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class IssueEnrollmentTokenTests
{
    [Fact]
    public void IssueEnrollmentToken_UsesSignedInAccountAndExpiresAfterOneMinute()
    {
        using MfaActions mfa = new();
        DateTimeOffset before = DateTimeOffset.UtcNow;

        IActionResult result = mfa.Controller.IssueEnrollmentToken();

        DateTimeOffset after = DateTimeOffset.UtcNow;
        object? body = result.Should().BeOfType<OkObjectResult>().Which.Value;
        string token = JsonSerializer.SerializeToElement(body).GetProperty("token").GetString()!;
        string json = mfa.EnrollmentTokens.Unprotect(token, out DateTimeOffset expires);
        JsonSerializer.Deserialize<EnrollmentTokenPayload>(json).Should().Be(
            new EnrollmentTokenPayload(mfa.User.Id.ToString(), mfa.User.Email!));
        expires.Should().BeOnOrAfter(before.AddSeconds(60)).And.BeOnOrBefore(after.AddSeconds(60));
        mfa.Http.Response.Headers.SetCookie.Should().BeEmpty();
    }

    [Fact]
    public void IssueEnrollmentToken_MissingEmail_ReturnsTheValidationError()
    {
        using MfaActions mfa = new(includeEmail: false);

        IActionResult result = mfa.Controller.IssueEnrollmentToken();

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Which;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthEmailClaimMissing.Code);
        mfa.Http.Response.Headers.SetCookie.Should().BeEmpty();
    }
}
