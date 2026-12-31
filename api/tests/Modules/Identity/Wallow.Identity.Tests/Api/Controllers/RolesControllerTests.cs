using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class RolesControllerTests
{
    private readonly IRoleCatalog _catalog = Substitute.For<IRoleCatalog>();
    private readonly IRolePermissionLookup _rolePermissionLookup = Substitute.For<IRolePermissionLookup>();
    private readonly RolesController _controller;

    public RolesControllerTests() => _controller = new RolesController(_catalog, _rolePermissionLookup);
}
