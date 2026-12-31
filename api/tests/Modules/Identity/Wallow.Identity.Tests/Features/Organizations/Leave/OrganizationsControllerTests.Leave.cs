using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task Leave_TakesTheCallerFromTheirTokenAndNothingElse()
    {
        ActionResult result = await _controller.Leave(_tenantOrgId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).LeaveAsync(
            _tenantOrgId, _userId, Arg.Any<CancellationToken>());
    }
}
