using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Decide a pending request. Approval grants only customer access.</summary>
    [HttpPost("tenants/{tenantId:guid}/products/{productId:guid}/requests/{userId:guid}")]
    public Task ReviewJoinRequest(Guid tenantId, Guid productId, Guid userId, JoinDecision request, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.ReviewAsync(Actor, tenantId, productId, userId, request, ct);
}
