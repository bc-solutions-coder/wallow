using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Revoke one product role.</summary>
    [HttpDelete("tenants/{tenantId:guid}/products/{productId:guid}/grants/{userId:guid}/{role}")]
    public Task RevokeRole(Guid tenantId, Guid productId, Guid userId, string role, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.RevokeAsync(Actor, tenantId, productId, userId, role, ct);
}
