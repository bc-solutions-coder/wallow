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
    public async Task CreateAdmin_WhenSetupNotRequired_ReturnsConflict()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(false);

        CreateAdminRequest request = new("admin@test.com", "P@ssword1", "Admin", "User", "Acme Inc");

        IActionResult result = await _controller.CreateAdmin(request, CancellationToken.None);

        ConflictObjectResult conflict = result.Should().BeOfType<ConflictObjectResult>().Subject;
        conflict.Value.Should().Be("Setup has already been completed.");
    }

    [Fact]
    public async Task CreateAdmin_WhenSetupRequired_AndCommandSucceeds_ReturnsNoContent()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _messageBus.InvokeAsync<Result>(Arg.Any<BootstrapAdminCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        CreateAdminRequest request = new("admin@test.com", "P@ssword1", "Admin", "User", "Acme Inc");

        IActionResult result = await _controller.CreateAdmin(request, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task CreateAdmin_ForwardsTheOrganizationNameToTheCommand()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _messageBus.InvokeAsync<Result>(Arg.Any<BootstrapAdminCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success());

        CreateAdminRequest request = new("admin@test.com", "P@ssword1", "Admin", "User", "Contoso");

        await _controller.CreateAdmin(request, CancellationToken.None);

        // Bootstrap needs the organization name to create the initial administrative membership.
        await _messageBus.Received(1).InvokeAsync<Result>(
            Arg.Is<BootstrapAdminCommand>(c => c.OrganizationName == "Contoso"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateAdmin_WhenSetupRequired_AndCommandFails_ReturnsConflict()
    {
        _messageBus.InvokeAsync<bool>(Arg.Any<IsSetupRequiredQuery>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _messageBus.InvokeAsync<Result>(Arg.Any<BootstrapAdminCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(new ErrorCatalogEntry("Admin.Exists", ErrorKind.BusinessRule, "Admin already exists")));

        CreateAdminRequest request = new("admin@test.com", "P@ssword1", "Admin", "User", "Acme Inc");

        IActionResult result = await _controller.CreateAdmin(request, CancellationToken.None);

        ConflictObjectResult conflict = result.Should().BeOfType<ConflictObjectResult>().Subject;
        conflict.Value.Should().Be("Admin already exists");
    }
}
