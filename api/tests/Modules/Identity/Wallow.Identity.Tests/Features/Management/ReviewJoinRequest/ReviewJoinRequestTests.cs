using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Tests.Features.Management.ReviewJoinRequest;

public sealed class ReviewJoinRequestTests
{
    [Fact]
    public async Task ReviewJoinRequest_delegates_only_the_signed_in_actor_and_requested_target()
    {
        Guid actor = Guid.NewGuid();
        Guid tenantId = Guid.NewGuid();
        Guid productId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        JoinDecision request = new(true);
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

        await controller.ReviewJoinRequest(tenantId, productId, userId, request, directory, ct);

        await directory.Received(1).ReviewAsync(actor, tenantId, productId, userId, request, ct);
    }
}
