using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerEmailChangeTests
{
    [Fact]
    public async Task ConfirmEmailChange_WithValidToken_ReturnsOkAndPublishesEvent()
    {
        WallowUser user = CreateTestUser();

        typeof(WallowUser).GetProperty(nameof(WallowUser.PendingEmailExpiry))!
            .SetValue(user, new DateTimeOffset(2026, 3, 29, 13, 0, 0, TimeSpan.Zero));
        typeof(WallowUser).GetProperty(nameof(WallowUser.PendingEmail))!
            .SetValue(user, NewEmail);
        _userManager.FindByIdAsync(_userId.ToString()).Returns(user);
        _userManager.ChangeEmailAsync(user, NewEmail, "valid-token").Returns(IdentityResult.Success);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.ConfirmEmailChange("valid-token", _userId.ToString(), NewEmail);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"succeeded\":true");

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserEmailChangedEvent>(e =>
            e.UserId == _userId &&
            e.OldEmail == TestEmail &&
            e.NewEmail == NewEmail));
    }

    [Fact]
    public async Task ConfirmEmailChange_WhenExpired_AnswersTokenExpired()
    {
        WallowUser user = CreateTestUser();

        typeof(WallowUser).GetProperty(nameof(WallowUser.PendingEmailExpiry))!
            .SetValue(user, new DateTimeOffset(2026, 3, 29, 11, 0, 0, TimeSpan.Zero));
        _userManager.FindByIdAsync(_userId.ToString()).Returns(user);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.ConfirmEmailChange("expired-token", _userId.ToString(), NewEmail);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenExpired.Code);
    }

    [Fact]
    public async Task ConfirmEmailChange_WithInvalidToken_AnswersTokenInvalid()
    {
        WallowUser user = CreateTestUser();
        typeof(WallowUser).GetProperty(nameof(WallowUser.PendingEmailExpiry))!
            .SetValue(user, new DateTimeOffset(2026, 3, 29, 13, 0, 0, TimeSpan.Zero));
        _userManager.FindByIdAsync(_userId.ToString()).Returns(user);
        _userManager.ChangeEmailAsync(user, NewEmail, "bad-token")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "InvalidToken", Description = "Invalid token" }));

        IActionResult result = await _controller.ConfirmEmailChange("bad-token", _userId.ToString(), NewEmail);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
    }

    [Fact]
    public async Task ConfirmEmailChange_WhenUserNotFound_AnswersTokenInvalid()
    {
        _userManager.FindByIdAsync(_userId.ToString()).Returns((WallowUser?)null);

        IActionResult result = await _controller.ConfirmEmailChange("token", _userId.ToString(), NewEmail);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
    }
}
