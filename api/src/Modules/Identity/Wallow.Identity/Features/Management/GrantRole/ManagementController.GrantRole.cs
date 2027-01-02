using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Grant a permitted product role to another active member.</summary>
    [HttpPut("tenants/{tenantId:guid}/products/{productId:guid}/grants/{userId:guid}/{role}")]
    public Task GrantRole(Guid tenantId, Guid productId, Guid userId, string role, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.GrantAsync(Actor, tenantId, productId, userId, role, ct);
}
