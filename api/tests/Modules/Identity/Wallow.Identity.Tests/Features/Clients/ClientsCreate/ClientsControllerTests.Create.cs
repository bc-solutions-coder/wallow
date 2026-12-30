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
    public async Task Create_ReturnsCreatedWithClientAndSecret()
    {
        object createdApp = new object();
        _applicationManager.CreateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(createdApp));
        _applicationManager.GetIdAsync(createdApp, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("new-id"));

        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"]);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        created.ActionName.Should().Be(nameof(ClientsController.GetById));
        ClientResponse client = created.Value.Should().BeOfType<ClientResponse>().Subject;
        client.Id.Should().Be("new-id");
        client.Name.Should().Be("My App");
        client.ClientId.Should().NotBeNullOrEmpty();
        client.ClientSecret.Should().NotBeNullOrEmpty();
        client.RedirectUris.Should().ContainSingle("https://example.com/callback");
        client.PostLogoutRedirectUris.Should().ContainSingle("https://example.com/logout");

        await _applicationManager.Received(1)
            .CreateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("http://app.example.com/callback")]
    [InlineData("https://app.example.com/callback#fragment")]
    [InlineData("/relative/callback")]
    public async Task Create_WithARefusedRedirectUri_ReturnsValidationProblem(string redirectUri)
    {
        CreateClientRequest request = new("My App", [redirectUri], ["https://example.com/logout"]);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        ObjectResult problem = result.Result.Should().BeAssignableTo<ObjectResult>().Subject;
        ValidationProblemDetails details = problem.Value.Should().BeOfType<ValidationProblemDetails>().Subject;
        details.Errors.Should().ContainKey(nameof(CreateClientRequest.RedirectUris));
        await _applicationManager.DidNotReceive()
            .CreateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_WithLoopbackHttpRedirectUri_IsAccepted()
    {
        StubCreate();
        CreateClientRequest request = new("Local App", ["http://localhost:3000/callback"], []);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        result.Result.Should().BeOfType<CreatedAtActionResult>();
    }

    [Fact]
    public async Task Create_WithNoScopesRequested_PermitsTheSignInBaseline()
    {
        List<OpenIddictApplicationDescriptor> captured = StubCreate();

        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"]);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        ClientResponse client = result.Result.Should().BeOfType<CreatedAtActionResult>()
            .Which.Value.Should().BeOfType<ClientResponse>().Subject;
        client.Scopes.Should().BeEquivalentTo("openid", "profile", "email", "roles", "offline_access");
        ScopePermissionsOf(captured.Single()).Should().BeEquivalentTo(
            "scp:openid", "scp:profile", "scp:email", "scp:roles", "scp:offline_access");
    }

    [Fact]
    public async Task Create_WithScopesRequested_PermitsExactlyThose()
    {
        List<OpenIddictApplicationDescriptor> captured = StubCreate();

        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"],
            Scopes: ["openid", "storage.read"]);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        ClientResponse client = result.Result.Should().BeOfType<CreatedAtActionResult>()
            .Which.Value.Should().BeOfType<ClientResponse>().Subject;
        client.Scopes.Should().BeEquivalentTo("openid", "storage.read");
        ScopePermissionsOf(captured.Single()).Should().BeEquivalentTo("scp:openid", "scp:storage.read");
    }

    [Fact]
    public async Task Create_WithAScopeTheServerDoesNotIssue_ReturnsValidationProblem()
    {
        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"],
            Scopes: ["openid", "billing.read"]);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        result.Result.Should().BeAssignableTo<ObjectResult>()
            .Which.Value.Should().BeOfType<ValidationProblemDetails>();
        await _applicationManager.DidNotReceive()
            .CreateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Create_WithFrontchannelLogoutUri_SetsItOnTheDescriptorAndEchoesIt()
    {
        List<OpenIddictApplicationDescriptor> captured = StubCreate();

        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"],
            FrontchannelLogoutUri: "https://example.com/bff/frontchannel-logout");

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        ClientResponse client = created.Value.Should().BeOfType<ClientResponse>().Subject;
        client.FrontchannelLogoutUri.Should().Be("https://example.com/bff/frontchannel-logout");

        captured.Should().ContainSingle();
        captured[0].GetFrontchannelLogoutUri()!.AbsoluteUri
            .Should().Be("https://example.com/bff/frontchannel-logout");
    }

    [Fact]
    public async Task Create_WithoutFrontchannelLogoutUri_LeavesTheDescriptorWithoutOne()
    {
        List<OpenIddictApplicationDescriptor> captured = StubCreate();

        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"]);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        CreatedAtActionResult created = result.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        ClientResponse client = created.Value.Should().BeOfType<ClientResponse>().Subject;
        client.FrontchannelLogoutUri.Should().BeNull();

        captured.Should().ContainSingle();
        captured[0].GetFrontchannelLogoutUri().Should().BeNull();
    }

    [Theory]
    [InlineData("/bff/frontchannel-logout")]
    [InlineData("not a uri")]
    [InlineData("javascript:alert(1)")]
    public async Task Create_WithAFrontchannelLogoutUriThatIsNotAbsoluteHttp_ReturnsValidationProblem(string uri)
    {
        // Front-channel logout embeds this URL in an iframe; require an absolute HTTP(S) URL.
        CreateClientRequest request = new(
            "My App",
            ["https://example.com/callback"],
            ["https://example.com/logout"],
            FrontchannelLogoutUri: uri);

        ActionResult<ClientResponse> result = await _controller.Create(request, CancellationToken.None);

        result.Result.Should().BeAssignableTo<ObjectResult>()
            .Which.Value.Should().BeOfType<ValidationProblemDetails>();
        await _applicationManager.DidNotReceive()
            .CreateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>());
    }
}
