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
    public async Task GetById_WhenExists_ReturnsOkWithClient()
    {
        object app = new object();
        _applicationManager.FindByIdAsync("id-1", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(app));
        _applicationManager.GetClientIdAsync(app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                OpenIddictApplicationDescriptor descriptor = callInfo.ArgAt<OpenIddictApplicationDescriptor>(0);
                descriptor.DisplayName = "Test App";
                descriptor.RedirectUris.Add(new Uri("https://example.com/callback"));
                return ValueTask.CompletedTask;
            });

        ActionResult<ClientResponse> result = await _controller.GetById("id-1", CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ClientResponse client = ok.Value.Should().BeOfType<ClientResponse>().Subject;
        client.Id.Should().Be("id-1");
        client.ClientId.Should().Be("client-1");
        client.Name.Should().Be("Test App");
        client.RedirectUris.Should().ContainSingle("https://example.com/callback");
    }

    [Fact]
    public async Task GetById_ReportsTheScopesTheClientMayRequest()
    {
        object app = new object();
        _applicationManager.FindByIdAsync("id-1", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(app));
        _applicationManager.GetClientIdAsync(app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                OpenIddictApplicationDescriptor descriptor = callInfo.ArgAt<OpenIddictApplicationDescriptor>(0);
                descriptor.Permissions.Add(OpenIddictConstants.Permissions.Endpoints.Token);
                descriptor.Permissions.Add("scp:openid");
                descriptor.Permissions.Add("scp:storage.read");
                return ValueTask.CompletedTask;
            });

        ActionResult<ClientResponse> result = await _controller.GetById("id-1", CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ClientResponse client = ok.Value.Should().BeOfType<ClientResponse>().Subject;
        client.Scopes.Should().BeEquivalentTo("openid", "storage.read");
    }

    [Fact]
    public async Task GetById_WhenNotFound_ReturnsNotFound()
    {
        _applicationManager.FindByIdAsync("missing", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(null));

        ActionResult<ClientResponse> result = await _controller.GetById("missing", CancellationToken.None);

        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetById_ReportsTheFrontchannelLogoutUri()
    {
        object app = new object();
        _applicationManager.FindByIdAsync("id-1", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<object?>(app));
        _applicationManager.GetClientIdAsync(app, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                OpenIddictApplicationDescriptor descriptor = callInfo.ArgAt<OpenIddictApplicationDescriptor>(0);
                descriptor.DisplayName = "App One";
                descriptor.SetFrontchannelLogoutUri(new Uri("https://example.com/bff/frontchannel-logout"));
                return ValueTask.CompletedTask;
            });

        ActionResult<ClientResponse> result = await _controller.GetById("id-1", CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        ClientResponse client = ok.Value.Should().BeOfType<ClientResponse>().Subject;
        client.FrontchannelLogoutUri.Should().Be("https://example.com/bff/frontchannel-logout");
    }
}
