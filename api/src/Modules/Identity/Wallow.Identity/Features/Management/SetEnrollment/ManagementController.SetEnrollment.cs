using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Configure explicit product enrollment. New products require invitations.</summary>
    [HttpPut("tenants/{tenantId:guid}/products/{productId:guid}/enrollment")]
    public Task SetEnrollment(Guid tenantId, Guid productId, EnrollmentMode request, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.SetEnrollmentAsync(Actor, tenantId, productId, request, ct);
}
