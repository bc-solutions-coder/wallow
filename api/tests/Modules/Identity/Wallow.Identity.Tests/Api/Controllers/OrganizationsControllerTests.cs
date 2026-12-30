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
    private static readonly string[] _userRole = ["user"];
    private readonly IOrganizationService _orgService;
    private readonly IMembershipReviewService _membershipReview;
    private readonly ITenantContext _tenantContext;
    private readonly IOrganizationAccessPolicy _accessPolicy;
    private readonly OrganizationsController _controller;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _tenantOrgId = Guid.NewGuid();

    public OrganizationsControllerTests()
    {
        _orgService = Substitute.For<IOrganizationService>();
        _membershipReview = Substitute.For<IMembershipReviewService>();
        _tenantContext = Substitute.For<ITenantContext>();
        _tenantContext.TenantId.Returns(TenantId.Create(_tenantOrgId));
        _accessPolicy = Substitute.For<IOrganizationAccessPolicy>();
        _controller = new OrganizationsController(_orgService, _membershipReview, _tenantContext, _accessPolicy);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _userId.ToString()),
            new Claim(ClaimTypes.Email, "creator@test.com")
        }, "TestAuth"));
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
    }

    #region GetMembers

    [Fact]
    public async Task GetMembers_ReturnsOkWithMemberList()
    {
        List<UserDto> members =
        [
            new UserDto(Guid.NewGuid(), "a@test.com", "Alice", "Smith", true, _userRole)
        ];
        _orgService.GetMembersAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(members);

        ActionResult<IReadOnlyList<UserDto>> result = await _controller.GetMembers(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        IReadOnlyList<UserDto> response = ok.Value.Should().BeAssignableTo<IReadOnlyList<UserDto>>().Subject;
        response.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetMembers_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();

        ActionResult<IReadOnlyList<UserDto>> result = await _controller.GetMembers(otherOrgId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().GetMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    #endregion

    #region AddMember

    [Fact]
    public async Task AddMember_ReturnsNoContent()
    {
        Guid memberId = Guid.NewGuid();
        AddMemberRequest request = new(memberId, "manager");

        ActionResult result = await _controller.AddMember(_tenantOrgId, request, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _orgService.Received(1).AddMemberAsync(_tenantOrgId, memberId, "manager", Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddMember_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();
        AddMemberRequest request = new(Guid.NewGuid(), "user");

        ActionResult result = await _controller.AddMember(otherOrgId, request, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().AddMemberAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    #endregion

    #region RemoveMember

    [Fact]
    public async Task RemoveMember_ReturnsNoContent()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.RemoveMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _orgService.Received(1).RemoveMemberAsync(_tenantOrgId, memberId, Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemoveMember_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.RemoveMember(otherOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().RemoveMemberAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    #endregion

    #region MembershipReview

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

    // Forward the authenticated reviewer as the audit actor.
    [Fact]
    public async Task ApproveMember_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.ApproveMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).ApproveAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DenyMember_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.DenyMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).DenyAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClearDenial_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.ClearDenial(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).ClearDenialAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SuspendMember_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.SuspendMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).SuspendAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReinstateMember_RecordsTheSignedInReviewerAsTheActor()
    {
        Guid memberId = Guid.NewGuid();

        ActionResult result = await _controller.ReinstateMember(_tenantOrgId, memberId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).ReinstateAsync(
            _tenantOrgId, memberId, _userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Leave_TakesTheCallerFromTheirTokenAndNothingElse()
    {
        ActionResult result = await _controller.Leave(_tenantOrgId, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _membershipReview.Received(1).LeaveAsync(
            _tenantOrgId, _userId, Arg.Any<CancellationToken>());
    }

    #endregion
}
