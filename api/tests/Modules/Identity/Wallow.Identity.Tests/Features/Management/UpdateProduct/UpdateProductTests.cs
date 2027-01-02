using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Features.Management.UpdateProduct;

public sealed class UpdateProductTests
{
    [Fact]
    public async Task UpdateProduct_binds_the_authenticated_actor_and_exact_resource()
    {
        Guid actor = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        DirectoryEntry request = new("Orders", "orders");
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

        await controller.UpdateProduct(tenantId, productId, request, ct);

        await directory.Received(1).UpdateProductAsync(actor, tenantId, productId, request, ct);
    }
}
