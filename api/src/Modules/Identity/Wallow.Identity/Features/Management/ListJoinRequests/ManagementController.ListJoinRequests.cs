using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>List pending signup requests.</summary>
    [HttpGet("tenants/{tenantId:guid}/products/{productId:guid}/requests")]
    public Task<IReadOnlyList<JoinApplicant>> ListJoinRequests(Guid tenantId, Guid productId, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.ApplicantsAsync(Actor, tenantId, productId, ct);
}
