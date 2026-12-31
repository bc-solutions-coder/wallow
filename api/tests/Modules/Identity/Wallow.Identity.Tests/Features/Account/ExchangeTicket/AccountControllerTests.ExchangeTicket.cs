using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    [Fact]
    public async Task ExchangeTicket_WithInvalidTicket_ReturnsBadRequest()
    {
        // Simulate failure while unprotecting the ticket.
        IDataProtector innerProtector = Substitute.For<IDataProtector>();
        _dataProtectionProvider.CreateProtector("SignInTicket").Returns(innerProtector);
        innerProtector.CreateProtector("").Returns(innerProtector);
        innerProtector.When(p => p.Unprotect(Arg.Any<byte[]>()))
            .Do(_ => throw new System.Security.Cryptography.CryptographicException());

        IActionResult result = await _controller.ExchangeTicket("invalid-ticket", null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }
}
