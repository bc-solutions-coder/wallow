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
    public async Task GetAll_ReturnsOkWithClients()
    {
        object app1 = new object();
        object app2 = new object();

        _applicationManager.ListAsync(int.MaxValue, 0, Arg.Any<CancellationToken>())
            .Returns(ToAsyncEnumerable(app1, app2));

        _applicationManager.GetIdAsync(app1, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("id-1"));
        _applicationManager.GetClientIdAsync(app1, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-1"));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app1, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                OpenIddictApplicationDescriptor descriptor = callInfo.ArgAt<OpenIddictApplicationDescriptor>(0);
                descriptor.DisplayName = "App One";
                descriptor.RedirectUris.Add(new Uri("https://example.com/callback"));
                descriptor.PostLogoutRedirectUris.Add(new Uri("https://example.com/logout"));
                return ValueTask.CompletedTask;
            });

        _applicationManager.GetIdAsync(app2, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("id-2"));
        _applicationManager.GetClientIdAsync(app2, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("client-2"));
        _applicationManager.PopulateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), app2, Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                OpenIddictApplicationDescriptor descriptor = callInfo.ArgAt<OpenIddictApplicationDescriptor>(0);
                descriptor.DisplayName = "App Two";
                return ValueTask.CompletedTask;
            });

        ActionResult<IReadOnlyList<ClientResponse>> result = await _controller.GetAll(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<ClientResponse> clients = ok.Value.Should().BeOfType<List<ClientResponse>>().Subject;
        clients.Should().HaveCount(2);
        clients[0].Id.Should().Be("id-1");
        clients[0].ClientId.Should().Be("client-1");
        clients[0].Name.Should().Be("App One");
        clients[0].RedirectUris.Should().ContainSingle("https://example.com/callback");
        clients[1].Id.Should().Be("id-2");
        clients[1].Name.Should().Be("App Two");
    }

    [Fact]
    public async Task GetAll_WhenEmpty_ReturnsEmptyList()
    {
        _applicationManager.ListAsync(int.MaxValue, 0, Arg.Any<CancellationToken>())
            .Returns(ToAsyncEnumerable());

        ActionResult<IReadOnlyList<ClientResponse>> result = await _controller.GetAll(CancellationToken.None);

        OkObjectResult ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        List<ClientResponse> clients = ok.Value.Should().BeOfType<List<ClientResponse>>().Subject;
        clients.Should().BeEmpty();
    }
}
