using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Features.Management.ListJoinRequests;

public sealed class ListJoinRequestsTests
{
    [Fact]
    public async Task ListJoinRequests_delegates_only_the_signed_in_actor_and_requested_target()
    {
        Guid actor = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        CancellationToken ct = TestContext.Current.CancellationToken;
        IAdmissionDirectory directory = Substitute.For<IAdmissionDirectory>();
        ManagementController controller = new(Substitute.For<IManagementDirectory>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", actor.ToString())], "Bearer"))
                }
            }
        };

        await controller.ListJoinRequests(tenantId, productId, directory, ct);

        await directory.Received(1).ApplicantsAsync(actor, tenantId, productId, ct);
    }
}
