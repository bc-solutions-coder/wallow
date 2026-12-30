using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    [Fact]
    public async Task ValidateRedirectUri_WithNullUri_ReturnsFalse()
    {
        IActionResult result = await _controller.ValidateRedirectUri(null, null, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("false");
    }

    [Fact]
    public async Task ValidateRedirectUri_WithAllowedUri_ReturnsTrue()
    {
        _redirectUriValidator.IsAllowedAsync("http://localhost:5002", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.ValidateRedirectUri("http://localhost:5002", null, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("true");
    }

    [Fact]
    public async Task ValidateRedirectUri_WithDisallowedUri_ReturnsFalse()
    {
        _redirectUriValidator.IsAllowedAsync("http://evil.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.ValidateRedirectUri("http://evil.com", null, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("false");
    }
}
