using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task GetClientTenant_NotFound_AnswersNotFoundProblem()
    {
        _clientTenantResolver.ResolveAsync("unknown-client", Arg.Any<CancellationToken>())
            .Returns((ClientTenantInfo?)null);

        IActionResult result = await _controller.GetClientTenant("unknown-client");

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(SharedErrors.NotFound.Code);
    }

    [Fact]
    public async Task GetClientTenant_Found_ReturnsOkWithTenantInfo()
    {
        Guid tenantId = Guid.NewGuid();
        _clientTenantResolver.ResolveAsync("my-client", Arg.Any<CancellationToken>())
            .Returns(new ClientTenantInfo(tenantId, "My Org"));

        IActionResult result = await _controller.GetClientTenant("my-client");

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain(tenantId.ToString());
        json.Should().Contain("My Org");
    }
}
