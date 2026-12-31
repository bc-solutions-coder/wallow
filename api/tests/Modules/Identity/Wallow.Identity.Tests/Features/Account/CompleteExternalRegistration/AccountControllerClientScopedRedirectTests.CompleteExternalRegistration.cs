using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task CompleteExternalRegistration_ValidatesReturnUrlAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: false, returnUrl: ClientAUrl, clientId: ClientId);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain(Uri.EscapeDataString(ClientAUrl));
    }

    [Fact]
    public async Task CompleteExternalRegistration_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        await _controller.CompleteExternalRegistration(
            acceptedTerms: false, returnUrl: ClientAUrl, clientId: ClientId);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
