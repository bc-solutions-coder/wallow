using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginTests
{
    [Fact]
    public async Task ExternalLogin_WithEmptyProvider_AnswersProviderRequired()
    {
        IActionResult result = await _controller.ExternalLogin("", "http://localhost:5002");

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthProviderRequired.Code);
    }

    [Fact]
    public async Task ExternalLogin_WithUnregisteredProvider_AnswersProviderUnsupported()
    {
        _authSchemeProvider.GetSchemeAsync("FakeProvider")
            .Returns((AuthenticationScheme?)null);

        IActionResult result = await _controller.ExternalLogin("FakeProvider", "http://localhost:5002");

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthProviderUnsupported.Code);
    }

    [Fact]
    public async Task ExternalLogin_WithInvalidReturnUrl_RedirectsToError()
    {
        _authSchemeProvider.GetSchemeAsync("Google")
            .Returns(new AuthenticationScheme("Google", "Google", typeof(IAuthenticationHandler)));
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.ExternalLogin("Google", "http://evil.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error?reason=invalid_redirect_uri");
    }
}
