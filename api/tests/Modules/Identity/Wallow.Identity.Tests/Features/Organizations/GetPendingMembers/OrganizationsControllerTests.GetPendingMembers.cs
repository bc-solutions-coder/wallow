using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task GetPendingMembers_ReturnsOkWithTheQueue()
    {
        List<PendingMembershipDto> queue =
        [
            new PendingMembershipDto(Guid.NewGuid(), "ada@test.com", "Ada", "Lovelace", DateTimeOffset.UtcNow)
        ];
        _membershipReview.GetPendingAsync(_tenantOrgId, Arg.Any<CancellationToken>()).Returns(queue);

        ActionResult<IReadOnlyList<PendingMembershipDto>> result =
            await _controller.GetPendingMembers(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeAssignableTo<IReadOnlyList<PendingMembershipDto>>().Which.Should().HaveCount(1);
    }
}
