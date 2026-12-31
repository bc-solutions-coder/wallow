using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task Register_ValidatesReturnUrlAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupSuccessfulRegistration();

        await _controller.Register(new AccountRegisterRequest(
            TestEmail, TestPassword, TestPassword, ClientId, null, ClientAUrl));

        await _messageBus.Received(1).PublishAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            e.VerifyUrl.Contains($"returnUrl={Uri.EscapeDataString(ClientAUrl)}", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Register_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupSuccessfulRegistration();

        await _controller.Register(new AccountRegisterRequest(
            TestEmail, TestPassword, TestPassword, ClientId, null, ClientAUrl));

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
