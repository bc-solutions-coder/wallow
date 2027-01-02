using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Features.Me.JoinProduct;

public sealed class JoinProductTests
{
    [Fact]
    public async Task JoinProduct_delegates_only_the_signed_in_actor_and_requested_target()
    {
        Guid actor = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        CancellationToken ct = TestContext.Current.CancellationToken;
        IAdmissionDirectory directory = Substitute.For<IAdmissionDirectory>();
        MeController controller = new(Substitute.For<IOrganizationService>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString())], "Bearer"))
                }
            }
        };

        await controller.JoinProduct(tenantId, productId, directory, ct);

        await directory.Received(1).JoinAsync(actor, tenantId, productId, ct);
    }
}
