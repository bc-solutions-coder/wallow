using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task GetExternalProviders_WithNoDisplayName_UsesSchemeNameAsFallback()
    {
        List<AuthenticationScheme> schemes =
        [
            new AuthenticationScheme("google-oidc", null, typeof(IAuthenticationHandler))
        ];
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().ContainSingle().Which.Should().Be("google-oidc");
    }
}
