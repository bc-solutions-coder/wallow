using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Kernel.Extensions;

namespace Wallow.Identity.Api.Controllers;

public partial class MeController
{
    /// <summary>Request or join a single product according to its current policy.</summary>
    [HttpPost("tenants/{tenantId:guid}/products/{productId:guid}/join")]
    public Task<EnrollmentResult> JoinProduct(Guid tenantId, Guid productId, [FromServices] IAdmissionDirectory admissions, CancellationToken ct) =>
        admissions.JoinAsync(Guid.Parse(User.GetUserId()!), tenantId, productId, ct);
}
