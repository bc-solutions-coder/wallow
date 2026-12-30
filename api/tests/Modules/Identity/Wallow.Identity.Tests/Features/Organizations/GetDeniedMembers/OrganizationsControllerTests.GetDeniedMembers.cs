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
    public async Task GetDeniedMembers_ReturnsOkWithTheStandingDenials()
    {
        List<ReviewedMembershipDto> denied =
        [
            new ReviewedMembershipDto(
                Guid.NewGuid(), "ada@test.com", "Ada", "Lovelace",
                MembershipStatus.Denied, DateTimeOffset.UtcNow)
        ];
        _membershipReview.GetDeniedAsync(_tenantOrgId, Arg.Any<CancellationToken>()).Returns(denied);

        ActionResult<IReadOnlyList<ReviewedMembershipDto>> result =
            await _controller.GetDeniedMembers(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeAssignableTo<IReadOnlyList<ReviewedMembershipDto>>().Which.Should().HaveCount(1);
    }
}
