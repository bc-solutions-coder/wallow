using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Features.Management.ApproveSupport;

public sealed class ApproveSupportTests
{
    [Fact]
    public async Task ApproveSupport_binds_the_authenticated_actor_and_exact_resource()
    {
        Guid actor = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        Guid requestId = Guid.NewGuid();
        CancellationToken ct = TestContext.Current.CancellationToken;
        IManagementDirectory directory = Substitute.For<IManagementDirectory>();
        ManagementController controller = new(directory)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString())], "Bearer"))
                }
            }
        };

        await controller.ApproveSupport(tenantId, productId, requestId, ct);

        await directory.Received(1).ApproveAsync(actor, tenantId, productId, requestId, ct);
    }
}
