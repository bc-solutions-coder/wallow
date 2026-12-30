using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginClientIdFlowTests
{
    /// <summary>
    /// Preserve the client ID when redirecting back to accept terms.
    /// </summary>
    [Fact]
    public async Task CompleteExternalRegistration_TermsRequiredBounce_CarriesClientId()
    {
        AllowEveryReturnUrl();

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: false, returnUrl: ClientAUrl, clientId: ClientId);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("accept-terms?error=terms_required");
        redirect.Url.Should().Contain(ClientIdQueryParam);
    }
}
