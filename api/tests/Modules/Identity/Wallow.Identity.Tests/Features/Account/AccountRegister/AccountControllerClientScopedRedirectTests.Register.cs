using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Domain.Entities;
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

        await _mail.Received(1).RecordAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            e.VerifyUrl.Contains($"returnUrl={Uri.EscapeDataString(ClientAUrl)}", StringComparison.Ordinal)), Arg.Any<WallowUser>(), Arg.Any<string>());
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
