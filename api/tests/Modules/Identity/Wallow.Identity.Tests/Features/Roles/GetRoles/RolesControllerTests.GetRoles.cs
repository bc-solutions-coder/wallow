using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class RolesControllerTests
{
    [Fact]
    public async Task GetRolesPreservesTheCatalogNamesAndOrder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _catalog.GetNamesAsync(ct).Returns(Task.FromResult<IReadOnlyList<string?>>(["user", "admin", null]));

        ActionResult result = await _controller.GetRoles(ct);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeOfType<RoleResponse[]>().Which.Select(role => role.Name)
            .Should().Equal("user", "admin", null);
        await _catalog.Received(1).GetNamesAsync(ct);
    }
}
