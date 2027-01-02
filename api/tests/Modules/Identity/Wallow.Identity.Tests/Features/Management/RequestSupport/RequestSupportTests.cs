using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Features.Management.RequestSupport;

public sealed class RequestSupportTests
{
    [Fact]
    public async Task RequestSupport_binds_the_authenticated_actor_and_exact_resource()
    {
        Guid actor = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        SupportReason request = new("Restore service", DateTimeOffset.UtcNow.AddMinutes(10));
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

        await controller.RequestSupport(tenantId, productId, request, ct);

        await directory.Received(1).RequestAsync(actor, tenantId, productId, request, ct);
    }
}
