using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Infrastructure.Extensions;

#pragma warning disable CA2012 // Use ValueTasks correctly - NSubstitute requires ValueTask in Returns()

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class ClientsControllerTests
{
    [Fact]
    public async Task Update_WhenExists_ReturnsOkWithUpdatedClient()
    {
        object app = new object();
        _applicationManager.FindByIdAsync("id-1", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(app));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.CompletedTask);
        _applicationManager.GetClientIdAsync(app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));

        UpdateClientRequest request = new(
            "Updated Name",
            ["https://new.example.com/callback"],
            ["https://new.example.com/logout"]);

        ActionResult<ClientResponse> result = await _controller.Update("id-1", request, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ClientResponse client = ok.Value.Should().BeOfType<ClientResponse>().Subject;
        client.Id.Should().Be("id-1");
        client.Name.Should().Be("Updated Name");
        client.RedirectUris.Should().ContainSingle("https://new.example.com/callback");
        client.PostLogoutRedirectUris.Should().ContainSingle("https://new.example.com/logout");

        await _applicationManager.Received(1)
            .UpdateAsync(app, Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_WhenNotFound_ReturnsNotFound()
    {
        _applicationManager.FindByIdAsync("missing", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(null));

        UpdateClientRequest request = new("Name", [], []);

        ActionResult<ClientResponse> result = await _controller.Update("missing", request, CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Update_WithFrontchannelLogoutUri_SetsItOnTheDescriptor()
    {
        object app = new object();
        OpenIddictApplicationDescriptor? captured = null;
        _applicationManager.FindByIdAsync("id-1", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(app));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.CompletedTask);
        _applicationManager.UpdateAsync(app, Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                captured = callInfo.ArgAt<OpenIddictApplicationDescriptor>(1);
                return ValueTask.CompletedTask;
            });
        _applicationManager.GetClientIdAsync(app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));

        UpdateClientRequest request = new(
            "Updated Name",
            ["https://new.example.com/callback"],
            ["https://new.example.com/logout"],
            FrontchannelLogoutUri: "https://new.example.com/bff/frontchannel-logout");

        ActionResult<ClientResponse> result = await _controller.Update("id-1", request, CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ClientResponse client = ok.Value.Should().BeOfType<ClientResponse>().Subject;
        client.FrontchannelLogoutUri.Should().Be("https://new.example.com/bff/frontchannel-logout");

        captured.Should().NotBeNull();
        captured!.GetFrontchannelLogoutUri()!.AbsoluteUri
            .Should().Be("https://new.example.com/bff/frontchannel-logout");
    }

    [Fact]
    public async Task Update_WithoutFrontchannelLogoutUri_ClearsAnExistingOne()
    {
        // Omitting this field clears the existing front-channel logout URI.
        object app = new object();
        OpenIddictApplicationDescriptor? captured = null;
        _applicationManager.FindByIdAsync("id-1", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(app));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                OpenIddictApplicationDescriptor descriptor = callInfo.ArgAt<OpenIddictApplicationDescriptor>(0);
                descriptor.SetFrontchannelLogoutUri(new Uri("https://old.example.com/bff/frontchannel-logout"));
                return ValueTask.CompletedTask;
            });
        _applicationManager.UpdateAsync(app, Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                captured = callInfo.ArgAt<OpenIddictApplicationDescriptor>(1);
                return ValueTask.CompletedTask;
            });
        _applicationManager.GetClientIdAsync(app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));

        UpdateClientRequest request = new("Updated Name", [], []);

        await _controller.Update("id-1", request, CancellationToken.None);

        captured.Should().NotBeNull();
        captured!.GetFrontchannelLogoutUri().Should().BeNull();
    }
}
