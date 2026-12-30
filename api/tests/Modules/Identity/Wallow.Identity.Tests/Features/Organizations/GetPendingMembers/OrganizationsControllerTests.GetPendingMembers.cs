using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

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
