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

public class OrganizationsControllerTests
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

    #region Create

    [Fact]
    public async Task Create_WithValidRequest_ReturnsCreatedAtAction()
    {
        Guid orgId = Guid.NewGuid();
        CreateOrganizationRequest request = new("Acme Corp", " ACME.com. ");
        _orgService.CreateOrganizationAsync("Acme Corp", "acme.com", "creator@test.com", _userId, Arg.Any<CancellationToken>())
            .Returns(orgId);

        ActionResult<CreateOrganizationResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        created.ActionName.Should().Be(nameof(OrganizationsController.GetById));
        created.RouteValues!["id"].Should().Be(orgId);
        CreateOrganizationResponse response = created.Value.Should().BeOfType<CreateOrganizationResponse>().Subject;
        response.OrganizationId.Should().Be(orgId);
    }

    [Fact]
    public async Task Create_WithNullDomain_PassesNullToService()
    {
        Guid orgId = Guid.NewGuid();
        CreateOrganizationRequest request = new("No Domain Org", null);
        _orgService.CreateOrganizationAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(orgId);

        await _controller.Create(request, CancellationToken.None);

        await _orgService.Received(1).CreateOrganizationAsync("No Domain Org", null, "creator@test.com", _userId, Arg.Any<CancellationToken>());
    }

    #endregion

    #region GetAll

    [Fact]
    public async Task GetAll_ReturnsOkFilteredToCurrentTenant()
    {
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationDto(_tenantOrgId, "Tenant Org", "tenant.com", 5));

        ActionResult<IReadOnlyList<OrganizationDto>> result = await _controller.GetAll(null, 0, 20, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        IReadOnlyList<OrganizationDto> response = ok.Value.Should().BeAssignableTo<IReadOnlyList<OrganizationDto>>().Subject;
        response.Should().HaveCount(1);
        response[0].Id.Should().Be(_tenantOrgId);
    }

    [Theory]
    [InlineData("Acme", 0, 20, 1)]
    [InlineData("Other", 0, 20, 0)]
    [InlineData(null, 1, 20, 0)]
    [InlineData(null, 0, 0, 0)]
    public async Task GetAll_PagesOnlyTheResolvedTenant(string? search, int offset, int limit, int count)
    {
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(new OrganizationDto(_tenantOrgId, "Acme", null, 5));

        ActionResult<IReadOnlyList<OrganizationDto>> result = await _controller.GetAll(search, offset, limit, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeAssignableTo<IReadOnlyList<OrganizationDto>>().Subject.Should().HaveCount(count);
        await _orgService.DidNotReceiveWithAnyArgs().GetOrganizationsAsync(default, default, default, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("example..com")]
    [InlineData("-example.com")]
    [InlineData("example.123")]
    [InlineData("host")]
    public async Task Create_InvalidDomain_RejectsBeforeWriting(string domain)
    {
        ActionResult<CreateOrganizationResponse> result = await _controller.Create(new CreateOrganizationRequest("Example", domain), CancellationToken.None);

        result.Result.Should().BeAssignableTo<ObjectResult>();
        _controller.ModelState.IsValid.Should().BeFalse();
        await _orgService.DidNotReceiveWithAnyArgs().CreateOrganizationAsync(default!, default, default, default, TestContext.Current.CancellationToken);
    }

    #endregion

    #region GetById

    [Fact]
    public async Task GetById_WhenFound_ReturnsOk()
    {
        OrganizationDto org = new(_tenantOrgId, "Acme Corp", "acme.com", 10);
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns(org);

        ActionResult<OrganizationDto> result = await _controller.GetById(_tenantOrgId, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        OrganizationDto response = ok.Value.Should().BeOfType<OrganizationDto>().Subject;
        response.Id.Should().Be(_tenantOrgId);
        response.Name.Should().Be("Acme Corp");
    }

    [Fact]
    public async Task GetById_WhenNotFound_ReturnsNotFound()
    {
        _orgService.GetOrganizationByIdAsync(_tenantOrgId, Arg.Any<CancellationToken>())
            .Returns((OrganizationDto?)null);

        ActionResult<OrganizationDto> result = await _controller.GetById(_tenantOrgId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetById_WhenOrgIsNotCurrentTenant_ReturnsNotFound()
    {
        Guid otherOrgId = Guid.NewGuid();

        ActionResult<OrganizationDto> result = await _controller.GetById(otherOrgId, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
        await _orgService.DidNotReceive().GetOrganizationByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    #endregion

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
