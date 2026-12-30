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
    public async Task SuspendMember_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.SuspendMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).SuspendAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }
}
