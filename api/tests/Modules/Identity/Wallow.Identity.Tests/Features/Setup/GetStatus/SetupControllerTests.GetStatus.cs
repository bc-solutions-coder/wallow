using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Commands.BootstrapAdmin;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Application.Queries.IsSetupRequired;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class SetupControllerTests
{
    [Fact]
    public async Task GetStatus_WhenSetupRequired_ReturnsTrue()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);

        ActionResult<SetupStatusResponse> result = await _controller.GetStatus(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        SetupStatusResponse response = ok.Value.Should().BeOfType<SetupStatusResponse>().Subject;
        response.SetupRequired.Should().BeTrue();
    }

    [Fact]
    public async Task GetStatus_WhenSetupRequiredAndOneOrganizationIsSeeded_OffersItsName()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _organizationService
            .GetOrganizationsAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([Organization("Wallow")]);

        ActionResult<SetupStatusResponse> result = await _controller.GetStatus(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        SetupStatusResponse response = ok.Value.Should().BeOfType<SetupStatusResponse>().Subject;
        response.SetupRequired.Should().BeTrue();
        response.OrganizationName.Should().Be("Wallow");
    }

    [Fact]
    public async Task GetStatus_WhenSetupRequiredAndNoOrganizationExists_OffersNoName()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);

        ActionResult<SetupStatusResponse> result = await _controller.GetStatus(CancellationToken.None);

        SetupStatusResponse response = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<SetupStatusResponse>().Subject;
        response.OrganizationName.Should().BeNull();
    }

    [Fact]
    public async Task GetStatus_WhenSetupRequiredAndSeveralOrganizationsExist_OffersNoName()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _organizationService
            .GetOrganizationsAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([Organization("Wallow"), Organization("Contoso")]);

        ActionResult<SetupStatusResponse> result = await _controller.GetStatus(CancellationToken.None);

        SetupStatusResponse response = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<SetupStatusResponse>().Subject;
        response.OrganizationName.Should().BeNull();
    }

    [Fact]
    public async Task GetStatus_WhenSetupNotRequired_DoesNotDiscloseAnOrganizationName()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _organizationService
            .GetOrganizationsAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([Organization("Wallow")]);

        ActionResult<SetupStatusResponse> result = await _controller.GetStatus(CancellationToken.None);

        SetupStatusResponse response = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<SetupStatusResponse>().Subject;
        response.OrganizationName.Should().BeNull();
        await _organizationService.DidNotReceive()
            .GetOrganizationsAsync(Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetStatus_WhenSetupNotRequired_ReturnsFalse()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(false);

        ActionResult<SetupStatusResponse> result = await _controller.GetStatus(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        SetupStatusResponse response = ok.Value.Should().BeOfType<SetupStatusResponse>().Subject;
        response.SetupRequired.Should().BeFalse();
    }
}
