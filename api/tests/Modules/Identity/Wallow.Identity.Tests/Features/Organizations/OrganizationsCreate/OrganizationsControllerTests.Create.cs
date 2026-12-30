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
