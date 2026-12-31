using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task ValidateRedirectUri_ValidatesAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        IActionResult result = await _controller.ValidateRedirectUri(ClientAUrl, ClientId, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("true");
    }

    [Fact]
    public async Task ValidateRedirectUri_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        await _controller.ValidateRedirectUri(ClientAUrl, ClientId, CancellationToken.None);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
