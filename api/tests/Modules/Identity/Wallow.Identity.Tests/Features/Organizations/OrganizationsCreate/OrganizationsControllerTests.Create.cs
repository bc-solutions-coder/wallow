using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class OrganizationsControllerTests
{
    [Fact]
    public async Task Create_WithValidRequest_ReturnsCreatedAtAction()
    {
        _orgService.IsPlatformOperatorAsync(_userId, Arg.Any<CancellationToken>()).Returns(true);
        Guid orgId = Guid.NewGuid();
        CreateOrganizationRequest request = new("Acme Corp", " ACME.com. ");
        _orgService.CreateOrganizationAsync("Acme Corp", "acme.com", null, null, Arg.Any<CancellationToken>())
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
        _orgService.IsPlatformOperatorAsync(_userId, Arg.Any<CancellationToken>()).Returns(true);
        Guid orgId = Guid.NewGuid();
        CreateOrganizationRequest request = new("No Domain Org", null);
        _orgService.CreateOrganizationAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(orgId);

        await _controller.Create(request, CancellationToken.None);

        await _orgService.Received(1).CreateOrganizationAsync("No Domain Org", null, null, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_without_an_operator_assignment_does_not_grant_ownership()
    {
        ActionResult<CreateOrganizationResponse> result = await _controller.Create(
            new CreateOrganizationRequest("Hidden", null), TestContext.Current.CancellationToken);
        result.Result.Should().BeOfType<ForbidResult>();
        await _orgService.DidNotReceiveWithAnyArgs().CreateOrganizationAsync(default!, default, default, default, default);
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
}
