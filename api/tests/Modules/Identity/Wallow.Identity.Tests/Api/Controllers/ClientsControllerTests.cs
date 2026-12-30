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
    private static readonly Guid _testUserId = Guid.NewGuid();

    private readonly IOpenIddictApplicationManager _applicationManager;
    private readonly ClientsController _controller;

    public ClientsControllerTests()
    {
        _applicationManager = Substitute.For<IOpenIddictApplicationManager>();
        _controller = new ClientsController(_applicationManager);

        ClaimsPrincipal user = new(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, _testUserId.ToString())
        }, "test"));

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
    }

    #region Helpers

    private static IEnumerable<string> ScopePermissionsOf(OpenIddictApplicationDescriptor descriptor) =>
        descriptor.Permissions.Where(p =>
            p.StartsWith(OpenIddictConstants.Permissions.Prefixes.Scope, StringComparison.Ordinal));

    private List<OpenIddictApplicationDescriptor> StubCreate()
    {
        List<OpenIddictApplicationDescriptor> captured = [];
        object createdApp = new object();

        _applicationManager.CreateAsync(Arg.Any<OpenIddictApplicationDescriptor>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                captured.Add(callInfo.ArgAt<OpenIddictApplicationDescriptor>(0));
                return ValueTask.FromResult(createdApp);
            });
        _applicationManager.GetIdAsync(createdApp, Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("new-id"));

        return captured;
    }

    private static async IAsyncEnumerable<object> ToAsyncEnumerable(params object[] items)
    {
        foreach (object item in items)
        {
            yield return item;
        }

        await Task.CompletedTask;
    }

    #endregion
}
