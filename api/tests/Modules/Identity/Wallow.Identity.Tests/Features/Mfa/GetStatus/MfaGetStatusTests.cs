using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;

namespace Wallow.Identity.Tests.Api.Controllers;

public sealed class MfaGetStatusTests
{
    [Theory]
    [InlineData("[\"hash-a\",\"hash-b\"]", 2)]
    [InlineData("unreadable", 0)]
    [InlineData(null, 0)]
    public async Task GetStatus_ReportsOnlyMethodAndRemainingCount(string? codes, int count)
    {
        using MfaActions mfa = new();
        mfa.User.EnableMfa("totp", "test-only-secret");
        if (codes is not null)
        {
            mfa.User.SetBackupCodes(codes);
        }
        mfa.Users.FindByIdAsync(mfa.User.Id.ToString()).Returns(mfa.User);

        IActionResult result = await mfa.Controller.GetStatus();

        JsonElement body = JsonSerializer.SerializeToElement(result.Should().BeOfType<OkObjectResult>().Which.Value);
        body.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo(
            ["enabled", "method", "backupCodeCount"]);
        body.GetProperty("enabled").GetBoolean().Should().BeTrue();
        body.GetProperty("method").GetString().Should().Be("totp");
        body.GetProperty("backupCodeCount").GetInt32().Should().Be(count);
    }

    [Fact]
    public async Task GetStatus_MissingAccount_ReturnsUserNotFound()
    {
        using MfaActions mfa = new();
        mfa.Users.FindByIdAsync(mfa.User.Id.ToString()).Returns((WallowUser?)null);

        IActionResult result = await mfa.Controller.GetStatus();

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Which;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(IdentityErrors.UserNotFound.Code);
    }
}
