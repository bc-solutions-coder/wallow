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
    public async Task GetSuspendedMembers_ReturnsOkWithTheSuspensions()
    {
        List<ReviewedMembershipDto> suspended =
        [
            new ReviewedMembershipDto(
                Guid.NewGuid(), "ada@test.com", "Ada", "Lovelace",
                MembershipStatus.Suspended, DateTimeOffset.UtcNow)
        ];
        _membershipReview.GetSuspendedAsync(_tenantOrgId, Arg.Any<CancellationToken>()).Returns(suspended);

        ActionResult<IReadOnlyList<ReviewedMembershipDto>> result =
            await _controller.GetSuspendedMembers(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeAssignableTo<IReadOnlyList<ReviewedMembershipDto>>().Which.Should().HaveCount(1);
    }
}
