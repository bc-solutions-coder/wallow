using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;

namespace Wallow.Identity.Api.Controllers;

public partial class ManagementController
{
    /// <summary>Record an independent decision on a support request. This does not issue a data credential.</summary>
    [HttpPost("tenants/{tenantId:guid}/products/{productId:guid}/support/{requestId:guid}/approve")]
    public Task<SupportReview> ApproveSupport(Guid tenantId, Guid productId, Guid requestId, CancellationToken ct) =>
        directory.ApproveAsync(Actor, tenantId, productId, requestId, ct);
}
