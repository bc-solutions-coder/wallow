using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task SuspendMember_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.SuspendMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).SuspendAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }
}
